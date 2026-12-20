using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Channels;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Real-time notification stream (ADR-071): Server-Sent Events over the real pipeline. Every read is bounded by a cancellation token and the
/// stream is consumed by a background pump into a channel, so a missing event fails the test after a few seconds instead of hanging the suite.
/// The factory polls every second and re-checks the session every second (ApiFactory "Realtime:*").
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class NotificationStreamTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private const string Url = "/api/v1/me/notifications/stream";
    private static readonly TimeSpan TestBudget = TimeSpan.FromSeconds(45);
    private ApiFactory Api => db.Api;

    [SkippableFact]
    public async Task Stream_announces_only_the_callers_own_committed_notifications()
    {
        Skip.IfNot(db.Available, Skip_);
        using var budget = new CancellationTokenSource(TestBudget);
        var t = await TenantScenario.CreateAsync(db, Api);
        var maker = await t.SignInAsync(Api, "maker");
        var tenantId = await TenantIdAsync(t.Code);

        await using var s = await SseStream.OpenAsync(Api, maker.AccessToken, budget.Token);
        Assert.Equal(HttpStatusCode.OK, s.Status);
        Assert.Equal("text/event-stream", s.Response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(": connected", (await s.NextAsync(TimeSpan.FromSeconds(10))).Comment);

        // Someone else in the same tenant, and a user of another tenant, get notifications: the maker's stream says nothing about them.
        var colleague = await InsertAsync(tenantId, t.ApproverId, "Cho đồng nghiệp");
        var foreign = await InsertAsync(db.Data.TenantB, db.Data.UserB, "Doanh nghiệp khác");

        // A notification of the maker inside a transaction that has not committed (and then rolls back) is never announced.
        await using (var conn = new SqlConnection(db.AdminDbConnectionString))
        {
            await conn.OpenAsync(budget.Token);
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(budget.Token);
            await conn.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId;", new { tenantId }, tx);
            await conn.ExecuteAsync("""
                INSERT core.Notification (TenantId, UserId, Category, Title) VALUES (@tenantId, @u, 'TEST', N'Chưa ghi nhận');
                """, new { tenantId, u = t.MakerId }, tx);
            await s.ExpectNoEventAsync("notification", TimeSpan.FromSeconds(3));
            await tx.RollbackAsync(budget.Token);
        }

        var mine = await InsertAsync(tenantId, t.MakerId, "Hợp đồng chờ bạn duyệt", body: "Nội dung không được gửi qua luồng");
        var ev = await s.NextEventAsync("notification", TimeSpan.FromSeconds(10));
        var data = JsonDocument.Parse(ev.Data!).RootElement;
        Assert.Equal(mine, data.GetProperty("id").GetInt64());
        Assert.Equal(mine.ToString(), ev.Id);
        Assert.Equal("Hợp đồng chờ bạn duyệt", data.GetProperty("title").GetString());
        Assert.Equal("TEST", data.GetProperty("category").GetString());
        Assert.True(data.GetProperty("unread").GetInt32() >= 1);
        Assert.True(data.TryGetProperty("createdAt", out _));
        Assert.False(data.TryGetProperty("body", out _));                    // only {id, title, category, createdAt, unread}

        // Nothing else was announced: not the colleague's, not the other tenant's, not the rolled-back row.
        await s.ExpectNoEventAsync("notification", TimeSpan.FromSeconds(2.5));
        Assert.Equal([mine], s.Seen.Where(e => e.Event == "notification").Select(e => long.Parse(e.Id!)));
        Assert.DoesNotContain(s.Seen, e => e.Id == colleague.ToString() || e.Id == foreign.ToString());
        // Heartbeat comments keep the connection alive while nothing happens (2 s in tests, 25 s by default).
        Assert.Contains(s.Seen, e => e.Comment == ": ping");

        // The colleague's own stream does announce theirs.
        var approver = await t.SignInAsync(Api, "approver");
        await using var s2 = await SseStream.OpenAsync(Api, approver.AccessToken, budget.Token);
        Assert.Equal(HttpStatusCode.OK, s2.Status);
        await s2.NextAsync(TimeSpan.FromSeconds(10));
        var next = await InsertAsync(tenantId, t.ApproverId, "Việc mới của người duyệt");
        Assert.Equal(next.ToString(), (await s2.NextEventAsync("notification", TimeSpan.FromSeconds(10))).Id);
    }

    [SkippableFact]
    public async Task Stream_requires_a_valid_session_and_stops_when_it_is_revoked()
    {
        Skip.IfNot(db.Available, Skip_);
        using var budget = new CancellationTokenSource(TestBudget);
        var t = await TenantScenario.CreateAsync(db, Api);
        var maker = await t.SignInAsync(Api, "maker");

        // No token ⇒ 401 envelope; a token in the query string is not accepted either.
        await using (var anon = await SseStream.OpenAsync(Api, null, budget.Token))
            Assert.Equal((HttpStatusCode.Unauthorized, "UNAUTHORIZED"), (anon.Status, await anon.ErrorCodeAsync()));
        await using (var query = await SseStream.OpenAsync(Api, null, budget.Token, $"{Url}?access_token={maker.AccessToken}"))
            Assert.Equal(HttpStatusCode.Unauthorized, query.Status);
        await using (var bad = await SseStream.OpenAsync(Api, maker.AccessToken + "x", budget.Token))
            Assert.Equal(HttpStatusCode.Unauthorized, bad.Status);

        await using var s = await SseStream.OpenAsync(Api, maker.AccessToken, budget.Token);
        Assert.Equal(HttpStatusCode.OK, s.Status);
        await s.NextAsync(TimeSpan.FromSeconds(10));
        var token = maker.AccessToken;
        await TenantScenario.Ok(maker.Post("/api/v1/auth/logout"), HttpStatusCode.OK);

        // The revoked session is noticed at the next check: an "end" event, then the server closes the stream.
        var end = await s.NextEventAsync("end", TimeSpan.FromSeconds(10));
        Assert.Equal("SESSION_ENDED", JsonDocument.Parse(end.Data!).RootElement.GetProperty("reason").GetString());
        Assert.True(await s.EndsWithinAsync(TimeSpan.FromSeconds(10)));
        await using var again = await SseStream.OpenAsync(Api, token, budget.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, again.Status);
    }

    [SkippableFact]
    public async Task Stream_limits_concurrent_connections_per_user()
    {
        Skip.IfNot(db.Available, Skip_);
        using var budget = new CancellationTokenSource(TestBudget);
        var t = await TenantScenario.CreateAsync(db, Api);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");

        var open = new List<SseStream>();
        try
        {
            for (var i = 0; i < 5; i++)
            {
                var s = await SseStream.OpenAsync(Api, maker.AccessToken, budget.Token);
                open.Add(s);
                Assert.Equal(HttpStatusCode.OK, s.Status);
            }
            await using (var sixth = await SseStream.OpenAsync(Api, maker.AccessToken, budget.Token))
                Assert.Equal((HttpStatusCode.TooManyRequests, "REALTIME_STREAM_LIMIT"), (sixth.Status, await sixth.ErrorCodeAsync()));
            await using (var other = await SseStream.OpenAsync(Api, approver.AccessToken, budget.Token))
                Assert.Equal(HttpStatusCode.OK, other.Status);             // the limit is per user

            // Closing one tab frees a place (the server notices the disconnect and releases it).
            await open[0].DisposeAsync();
            open.RemoveAt(0);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            HttpStatusCode status;
            do
            {
                await using var retry = await SseStream.OpenAsync(Api, maker.AccessToken, budget.Token);
                status = retry.Status;
                if (status != HttpStatusCode.OK) await Task.Delay(200, budget.Token);
            } while (status != HttpStatusCode.OK && DateTime.UtcNow < deadline);
            Assert.Equal(HttpStatusCode.OK, status);
        }
        finally
        {
            foreach (var s in open) await s.DisposeAsync();
        }
    }

    private async Task<long> TenantIdAsync(string code)
    {
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        return await conn.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @code", new { code });
    }

    private async Task<long> InsertAsync(long tenantId, long userId, string title, string? body = null)
    {
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        return await conn.ExecuteScalarAsync<long>($"""
            EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId;
            INSERT core.Notification (TenantId, UserId, Category, Title, Body) OUTPUT inserted.Id VALUES (@tenantId, @userId, 'TEST', @title, @body);
            """, new { tenantId, userId, title, body });
    }

    /// <summary>One SSE message: a comment line, or an event with optional id / name / data.</summary>
    public sealed record Sse(string? Id, string? Event, string? Data, string? Comment);

    /// <summary>A stream read by a background pump into a channel; all waits are time-boxed.</summary>
    private sealed class SseStream : IAsyncDisposable
    {
        private readonly HttpClient _client;
        private readonly CancellationTokenSource _cts;
        private readonly Channel<Sse> _channel = Channel.CreateUnbounded<Sse>();
        private Task _pump = Task.CompletedTask;

        private SseStream(HttpClient client, HttpResponseMessage response, CancellationTokenSource cts)
        {
            _client = client;
            Response = response;
            _cts = cts;
        }

        public HttpResponseMessage Response { get; }
        public HttpStatusCode Status => Response.StatusCode;
        public List<Sse> Seen { get; } = [];

        public static async Task<SseStream> OpenAsync(ApiFactory api, string? token, CancellationToken outer, string url = Url)
        {
            var client = api.CreateClient();
            client.Timeout = Timeout.InfiniteTimeSpan; // bounded by the token below instead
            var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            connect.CancelAfter(TimeSpan.FromSeconds(15));
            var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, connect.Token);
            var s = new SseStream(client, res, cts);
            if (res.StatusCode == HttpStatusCode.OK) s._pump = Task.Run(() => s.PumpAsync(cts.Token));
            return s;
        }

        public async Task<string?> ErrorCodeAsync()
        {
            var text = await Response.Content.ReadAsStringAsync(_cts.Token);
            return JsonDocument.Parse(text).RootElement.GetProperty("error").GetProperty("code").GetString();
        }

        private async Task PumpAsync(CancellationToken ct)
        {
            try
            {
                using var reader = new StreamReader(await Response.Content.ReadAsStreamAsync(ct));
                string? id = null, ev = null, data = null;
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    if (line.Length == 0)
                    {
                        if (ev is not null || data is not null) await _channel.Writer.WriteAsync(new Sse(id, ev ?? "message", data, null), ct);
                        id = ev = data = null;
                    }
                    else if (line.StartsWith(':')) await _channel.Writer.WriteAsync(new Sse(null, null, null, line), ct);
                    else if (line.StartsWith("id: ")) id = line[4..];
                    else if (line.StartsWith("event: ")) ev = line[7..];
                    else if (line.StartsWith("data: ")) data = data is null ? line[6..] : data + "\n" + line[6..];
                }
            }
            catch (Exception) when (ct.IsCancellationRequested) { }
            catch (IOException) { }
            finally { _channel.Writer.TryComplete(); }
        }

        /// <summary>The next message (comment or event) within <paramref name="wait"/>; fails the test otherwise.</summary>
        public async Task<Sse> NextAsync(TimeSpan wait)
        {
            using var t = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            t.CancelAfter(wait);
            try
            {
                var m = await _channel.Reader.ReadAsync(t.Token);
                Seen.Add(m);
                return m;
            }
            catch (OperationCanceledException) { throw new TimeoutException($"No stream message within {wait}."); }
            catch (ChannelClosedException) { throw new InvalidOperationException("The stream ended."); }
        }

        public async Task<Sse> NextEventAsync(string name, TimeSpan wait)
        {
            var until = DateTime.UtcNow + wait;
            while (true)
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) throw new TimeoutException($"No '{name}' event within {wait}.");
                var m = await NextAsync(left);
                if (m.Event == name) return m;
            }
        }

        /// <summary>Reads for <paramref name="wait"/> and fails if an event called <paramref name="name"/> arrives.</summary>
        public async Task ExpectNoEventAsync(string name, TimeSpan wait)
        {
            var until = DateTime.UtcNow + wait;
            while (DateTime.UtcNow < until)
            {
                Sse m;
                try { m = await NextAsync(until - DateTime.UtcNow); }
                catch (TimeoutException) { return; }
                Assert.False(m.Event == name, $"Unexpected '{name}' event: {m.Data}");
            }
        }

        /// <summary>True when the server closes the stream within <paramref name="wait"/>.</summary>
        public async Task<bool> EndsWithinAsync(TimeSpan wait)
        {
            using var t = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            t.CancelAfter(wait);
            try
            {
                while (await _channel.Reader.WaitToReadAsync(t.Token))
                    if (_channel.Reader.TryRead(out var m)) Seen.Add(m);
                return true;
            }
            catch (OperationCanceledException) { return false; }
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync();
            Response.Dispose();
            try { await _pump.WaitAsync(TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
            _client.Dispose();
            _cts.Dispose();
        }
    }
}
