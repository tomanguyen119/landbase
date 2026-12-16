using System.Data;

namespace LandBase.Platform.Abstractions;

/// <summary>One SQL connection per scope with its session context already applied; nested transactions join the outer one.</summary>
public interface IDbSession
{
    IDbConnection Connection { get; }
    IDbTransaction? Transaction { get; }
    Task<T> InTransactionAsync<T>(Func<Task<T>> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default);
    Task InTransactionAsync(Func<Task> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default);
}
