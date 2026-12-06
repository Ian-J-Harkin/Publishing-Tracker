using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using PublishingTracker.Api.Extensions;
using PublishingTracker.Api.Sso;
using PublishingTracker.Application.Auth.Sso;
using PublishingTracker.Application.Interfaces;

namespace PublishingTracker.Api.Endpoints;

public sealed record SsoProviderDto(string Name, string DisplayName);

public sealed record SsoExchangeRequest(string? Code);

public sealed record SsoLinkIntentResponse(string Code);

public static class SsoEndpoints
{
    public static void MapSsoEndpoints(this WebApplication app)
    {
        app.MapGet("/api/auth/sso/providers", (SsoOptions options) =>
            Results.Ok(options.EnabledProviders
                .Select(p => new SsoProviderDto(p.Key, string.IsNullOrWhiteSpace(p.Value.DisplayName) ? p.Key : p.Value.DisplayName))
                .ToList()));

        app.MapPost("/api/auth/sso/link-intent", (
            Microsoft.AspNetCore.Http.HttpContext context,
            PublishingTracker.Application.Common.Interfaces.ICurrentUserService currentUserService,
            ISsoLinkIntentStore linkIntentStore) =>
        {
            var userId = currentUserService.UserId;
            if (userId is null)
                return ApiResults.Unauthorized("Unauthorized");

            return Results.Ok(new SsoLinkIntentResponse(linkIntentStore.Issue(userId.Value)));
        }).RequireAuthorization();

        app.MapGet("/api/auth/sso/{provider}/login", (string provider, string? linkCode, SsoOptions options, ISsoLinkIntentStore linkIntentStore) =>
        {
            if (!options.TryGetEnabled(provider, out var key, out _))
                return Results.NotFound();

            var properties = new AuthenticationProperties { RedirectUri = $"/api/auth/sso/{key}/complete" };
            properties.Items[SsoAuthenticationExtensions.ProviderPropertyKey] = key;

            if (!string.IsNullOrEmpty(linkCode))
            {
                if (!linkIntentStore.TryRedeem(linkCode, out var userId))
                    return ApiResults.BadRequest("Invalid or expired link request. Please try again from your profile page.");

                properties.Items[SsoAuthenticationExtensions.LinkUserIdPropertyKey] = userId.ToString();
            }

            return Results.Challenge(properties, [SsoAuthenticationExtensions.SchemeFor(key)]);
        }).RequireRateLimiting("sso");

        app.MapGet("/api/auth/sso/{provider}/complete", async (
            string provider,
            HttpContext context,
            SsoOptions options,
            IMediator mediator,
            ISsoCodeStore codeStore,
            ILoggerFactory loggerFactory) =>
        {
            if (!options.TryGetEnabled(provider, out var key, out var providerOptions))
                return Results.NotFound();

            var logger = loggerFactory.CreateLogger("SsoEndpoints");
            var callbackUrl = options.FrontendCallbackUrl!;
            var profileUrl = options.ResolvedFrontendProfileUrl;
            IResult Fail(string error) => Results.Redirect(SsoRedirects.ToFrontend(callbackUrl, "error", error));

            var external = await context.AuthenticateAsync(SsoAuthenticationExtensions.ExternalCookieScheme);
            if (external.Succeeded)
                await context.SignOutAsync(SsoAuthenticationExtensions.ExternalCookieScheme);

            if (!external.Succeeded || external.Principal is null)
            {
                logger.LogWarning("SSO completion for {Provider} without an external sign-in.", key);
                return Fail(FederatedLoginErrors.InvalidIdentity);
            }

            // The cookie must have been produced by the flow this provider started.
            string? startedBy = null;
            if (external.Properties?.Items.TryGetValue(SsoAuthenticationExtensions.ProviderPropertyKey, out startedBy) != true ||
                !string.Equals(startedBy, key, StringComparison.Ordinal))
            {
                logger.LogWarning("SSO completion provider mismatch: expected {Provider}.", key);
                return Fail(FederatedLoginErrors.InvalidIdentity);
            }

            var identity = ToExternalIdentity(external.Principal);

            // Account-linking flow (Step 7.3, started from the profile page): link to the already
            // signed-in user instead of finding-or-creating one, and return to the profile page.
            if (external.Properties?.Items.TryGetValue(SsoAuthenticationExtensions.LinkUserIdPropertyKey, out var linkUserIdRaw) == true &&
                int.TryParse(linkUserIdRaw, out var linkUserId))
            {
                IResult FailLink(string error) => Results.Redirect(SsoRedirects.ToFrontend(profileUrl, "linkError", error));
                try
                {
                    var linkResult = await mediator.Send(new LinkExternalLoginCommand(linkUserId, key, identity));
                    if (!linkResult.IsSuccess)
                    {
                        logger.LogWarning("SSO account linking via {Provider} refused: {Error}.", key, linkResult.ErrorMessage);
                        return FailLink(linkResult.ErrorMessage ?? LinkExternalLoginErrors.InvalidIdentity);
                    }

                    logger.LogInformation("SSO account linking via {Provider} succeeded for user {UserId}.", key, linkUserId);
                    return Results.Redirect(SsoRedirects.ToFrontend(profileUrl, "linked", key));
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "SSO account linking via {Provider} failed.", key);
                    return FailLink(LinkExternalLoginErrors.InvalidIdentity);
                }
            }

            try
            {
                var result = await mediator.Send(new FederatedLoginCommand(
                    key,
                    identity,
                    new FederatedLoginPolicy(providerOptions.AllowEmailLinking, providerOptions.AllowSignup)));

                if (!result.IsSuccess || result.Value is null)
                {
                    logger.LogWarning("SSO login via {Provider} refused: {Error}.", key, result.ErrorMessage);
                    return Fail(result.ErrorMessage ?? FederatedLoginErrors.InvalidIdentity);
                }

                logger.LogInformation("SSO login via {Provider} succeeded for {Email}.", key, result.Value.Email);
                return Results.Redirect(SsoRedirects.ToFrontend(callbackUrl, "code", codeStore.Issue(result.Value)));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "SSO login via {Provider} failed.", key);
                return Fail(FederatedLoginErrors.InvalidIdentity);
            }
        });

        app.MapPost("/api/auth/sso/exchange", (SsoExchangeRequest request, ISsoCodeStore codeStore) =>
            codeStore.TryRedeem(request.Code ?? string.Empty, out var response) && response is not null
                ? Results.Ok(response)
                : ApiResults.BadRequest("Invalid or expired sign-in code."))
            .RequireRateLimiting("sso");

        var linksGroup = app.MapGroup("/api/auth/sso/links").RequireAuthorization();

        linksGroup.MapGet("/", async (IMediator mediator) =>
        {
            var result = await mediator.Send(new GetLinkedProvidersQuery());
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : ApiResults.Unauthorized(result.ErrorMessage ?? "Unauthorized");
        });

        linksGroup.MapDelete("/{id:int}", async (int id, IMediator mediator) =>
        {
            var result = await mediator.Send(new UnlinkExternalLoginCommand(id));
            return result.IsSuccess ? Results.NoContent() : ApiResults.BadRequest(result.ErrorMessage ?? "Request failed");
        });
    }

    internal static ExternalIdentity ToExternalIdentity(ClaimsPrincipal principal)
    {
        var sub = principal.FindFirst("sub");
        var issuer = principal.FindFirstValue("iss") ?? sub?.Issuer ?? string.Empty;
        var emailVerifiedRaw = principal.FindFirstValue("email_verified");

        return new ExternalIdentity(
            Issuer: issuer,
            Subject: sub?.Value ?? string.Empty,
            Email: principal.FindFirstValue("email"),
            EmailVerified: bool.TryParse(emailVerifiedRaw, out var verified) && verified,
            GivenName: principal.FindFirstValue("given_name"),
            FamilyName: principal.FindFirstValue("family_name"));
    }
}
