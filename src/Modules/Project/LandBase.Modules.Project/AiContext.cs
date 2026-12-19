using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Project;

/// <summary>AI context protocol (ADR-029 / ADR-099): the project on screen, under the requester's permissions and project scope.</summary>
public sealed class ProjectContextResolver(ProjectService projects) : AiContextResolver
{
    public override string EntityType => "prj.Project";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await projects.GetAsync(id, ct), "projectDirectorUserId"), DataClass.Internal);
}
