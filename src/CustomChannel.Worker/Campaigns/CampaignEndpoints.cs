using CustomChannel.Application.Abstractions.Messaging;
using CustomChannel.Application.Abstractions.Results;
using CustomChannel.Application.Campaigns;
using CustomChannel.Application.Campaigns.StartCampaign;
using CustomChannel.Domain.Campaigns;

namespace CustomChannel.Worker.Campaigns;

internal static class CampaignEndpoints
{
    public static IEndpointRouteBuilder MapCampaignEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/campaigns/start", StartCampaignAsync)
            .WithName("StartCampaign")
            .WithTags("Campaigns")
            .WithSummary("Starts campaign processing (called by the monolith).")
            .WithDescription(
                "202: started (new campaign) or restarted (previous attempt Failed): the tracking record is InProgress, " +
                "channel settings are saved and the AudienceExport request is published. AudienceExport has not finished yet. " +
                "200: the campaign is already being processed (outcome AlreadyInProgress); nothing was started or changed. " +
                "409 campaign_already_finished: the campaign is Finished; nothing was changed. " +
                "400: invalid request. 422 / 500: a processing step failed; the campaign is marked Failed (best effort) " +
                "and a new request retries it.")
            .Produces<StartCampaignResponse>(StatusCodes.Status202Accepted)
            .Produces<StartCampaignResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
        return app;
    }

    /// <summary>
    /// Validates the request, sends the command to its handler and maps the handler's result to HTTP.
    /// The endpoint does not touch storage, the monolith or compensations: that is the handler's job.
    /// </summary>
    private static async Task<IResult> StartCampaignAsync(
        StartCampaignRequest request,
        ICommandHandler<StartCampaignCommand, CampaignRegistration> handler,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string[]> errors = request.Validate();
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        Result<CampaignRegistration> result = await handler.HandleAsync(request.ToCommand(), cancellationToken);

        if (result.IsFailure)
        {
            return ToProblem(result.Error);
        }

        StartCampaignResponse response = StartCampaignResponse.From(result.Value);
        return result.Value.Outcome == StartOutcome.AlreadyInProgress
            ? TypedResults.Ok(response)
            : TypedResults.Accepted((string?)null, response);
    }

    private static IResult ToProblem(Error error)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = error.Code };

        return error.Type switch
        {
            ErrorType.Conflict => TypedResults.Problem(
                title: "Campaign cannot be started.",
                detail: error.Message,
                statusCode: StatusCodes.Status409Conflict,
                extensions: extensions),
            ErrorType.Failure => TypedResults.Problem(
                title: "Campaign processing failed.",
                detail: error.Message,
                statusCode: StatusCodes.Status422UnprocessableEntity,
                extensions: extensions),
            // Unexpected errors are logged where they are caught; internal details are not returned.
            _ => TypedResults.Problem(
                title: "Campaign processing failed.",
                statusCode: StatusCodes.Status500InternalServerError,
                extensions: extensions),
        };
    }
}

/// <param name="Outcome">Started, Restarted or AlreadyInProgress.</param>
public sealed record StartCampaignResponse(
    string Outcome,
    Guid TenantId,
    Guid CampaignId,
    string TargetedAudienceName,
    DateTimeOffset CampaignCreationDate,
    int UserCount,
    string Status,
    DateTimeOffset CreatedAt)
{
    public static StartCampaignResponse From(CampaignRegistration registration)
    {
        TrackedCampaign tracked = registration.Campaign;
        return new(
            registration.Outcome.ToString(),
            tracked.Campaign.TenantId,
            tracked.Campaign.CampaignId,
            tracked.Campaign.TargetedAudienceName,
            tracked.Campaign.CampaignCreationDate,
            tracked.Campaign.UserCount,
            tracked.Status.ToString(),
            tracked.CreatedAt);
    }
}
