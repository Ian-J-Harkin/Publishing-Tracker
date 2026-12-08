using MediatR;
using Microsoft.AspNetCore.Mvc;
using PublishingTracker.Api.Extensions;
using PublishingTracker.Application.MatchReview.Commands;
using PublishingTracker.Application.MatchReview.Queries;

namespace PublishingTracker.Api.Endpoints;

public static class MatchReviewEndpoints
{
    public static void MapMatchReviewEndpoints(this WebApplication app)
    {
        var matchReviewGroup = app.MapGroup("/api/match-review").RequireAuthorization();

        matchReviewGroup.MapGet("/queue", async (
            [FromServices] IMediator mediator,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken cancellationToken = default) =>
        {
            var result = await mediator.Send(new GetMatchReviewQueueQuery(page, pageSize), cancellationToken);
            return result.IsSuccess ? Results.Ok(result.Value) : ApiResults.BadRequest(result.ErrorMessage ?? "Request failed");
        });

        matchReviewGroup.MapPost("/queue/{id:int}/resolve", async (
            [FromServices] IMediator mediator,
            int id,
            ResolveMatchReviewQueueItemRequest request,
            CancellationToken cancellationToken) =>
        {
            var result = await mediator.Send(new ResolveMatchReviewQueueItemCommand(id, request.EditionId), cancellationToken);
            return result.IsSuccess ? Results.NoContent() : ApiResults.BadRequest(result.ErrorMessage ?? "Request failed");
        })
        .RequireAuthorization(policy => policy.RequireRole("Admin"));

        matchReviewGroup.MapPost("/queue/{id:int}/dismiss", async (
            [FromServices] IMediator mediator,
            int id,
            CancellationToken cancellationToken) =>
        {
            var result = await mediator.Send(new DismissMatchReviewQueueItemCommand(id), cancellationToken);
            return result.IsSuccess ? Results.NoContent() : ApiResults.BadRequest(result.ErrorMessage ?? "Request failed");
        })
        .RequireAuthorization(policy => policy.RequireRole("Admin"));
    }

    public record ResolveMatchReviewQueueItemRequest(int EditionId);
}
