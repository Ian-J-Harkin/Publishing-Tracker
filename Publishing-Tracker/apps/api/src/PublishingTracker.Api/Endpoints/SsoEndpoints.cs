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

public static class SsoEndpoints
{
    public static void MapSsoEndpoints(this WebApplication app)
    {
        app.MapGet("/api/auth/sso/providers", (SsoOptions options) =>
            Results.Ok(options.EnabledProviders
                .Select(p => new SsoProviderDto(p.Key, string.IsNullOrWhiteSpace(p.Value.DisplayName) ? p.Key : p.Value.DisplayName))
                .ToList()));

        app.MapGet("/api/auth/sso/{provider}/login", (string provider, SsoOptions options) =>
        {
            if (!options.TryGetEnabled(provider, out var key, out _))
                return Results.NotFound();

            var properties = new AuthenticationProperties { RedirectUri = $"/api/auth/sso/{key}/complete" };
            properties.Items[SsoAuthenticationExtensions.ProviderPropertyKey] = key;
            return Results.Challenge(properties, [SsoAuthenticationExtensions.SchemeFor(key)]);
        });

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
                : ApiResults.BadRequest("Invalid or expired sign-in code."));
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
