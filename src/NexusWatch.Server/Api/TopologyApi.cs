using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public static class TopologyApi
{
    private const string RelationshipUrl = "/api/v1/topology/relationships";

    public static void MapTopologyApi(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api/v1").RequireAuthorization(Perm.Read);

        read.MapGet("/topology", async (TopologyService topology, CancellationToken ct, string? environment, Guid? groupId) =>
            Results.Ok(await topology.GraphAsync(environment, groupId, ct)));

        read.MapPost("/topology/relationships", async (RelationshipRequest r, TopologyService topology, CancellationToken ct) =>
                (await topology.AddRelationshipAsync(r, ct)).Created(RelationshipUrl))
            .RequireAuthorization(Perm.DevicesWrite);

        read.MapDelete("/topology/relationships/{id:guid}", async (Guid id, TopologyService topology, CancellationToken ct) =>
                (await topology.RemoveRelationshipAsync(id, ct)).NoContent())
            .RequireAuthorization(Perm.DevicesWrite);
    }
}
