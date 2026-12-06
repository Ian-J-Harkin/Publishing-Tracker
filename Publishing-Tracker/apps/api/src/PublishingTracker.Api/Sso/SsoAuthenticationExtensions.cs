using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace PublishingTracker.Api.Sso;

public static class SsoAuthenticationExtensions
{
    /// <summary>Short-lived cookie that carries the external principal from /signin-{key} to /complete only.</summary>
    public const string ExternalCookieScheme = "sso-external";

    /// <summary>Authentication property recording which provider started the flow.</summary>
    public const string ProviderPropertyKey = "sso_provider";

    /// <summary>Authentication property carrying the signed-in user id when this is an account-linking flow (Step 7.3), not a login.</summary>
    public const string LinkUserIdPropertyKey = "sso_link_user_id";

    public static string SchemeFor(string providerKey) => $"sso-{providerKey}";

    /// <summary>
    /// Binds and validates <see cref="SsoOptions"/>, then registers one OpenID Connect scheme per enabled provider.
    /// With no provider configured, only the (empty) options are registered.
    /// </summary>
    public static AuthenticationBuilder AddSso(this AuthenticationBuilder auth, IConfiguration configuration, IHostEnvironment environment)
    {
        var options = new SsoOptions();
        configuration.GetSection(SsoOptions.SectionName).Bind(options);

        var isDevOrTest = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        var errors = options.Validate(isDevOrTest);
        if (errors.Count > 0)
            throw new InvalidOperationException("Invalid SSO configuration: " + string.Join(" ", errors));

        auth.Services.AddSingleton(options);

        var enabled = options.EnabledProviders.ToList();
        if (enabled.Count == 0)
            return auth;

        var securePolicy = isDevOrTest ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        auth.AddCookie(ExternalCookieScheme, o =>
        {
            o.Cookie.Name = "__pt_sso";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = securePolicy;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        });

        foreach (var (key, provider) in enabled)
        {
            auth.AddOpenIdConnect(SchemeFor(key), provider.DisplayName ?? key, o =>
            {
                o.Authority = provider.Authority;
                o.ClientId = provider.ClientId;
                o.ClientSecret = provider.ClientSecret;
                o.CallbackPath = $"/signin-{key}";
                o.SignInScheme = ExternalCookieScheme;

                // Authorization-code flow with PKCE; query response mode keeps correlation cookies SameSite=Lax.
                o.ResponseType = OpenIdConnectResponseType.Code;
                o.ResponseMode = OpenIdConnectResponseMode.Query;
                o.UsePkce = true;

                o.Scope.Clear();
                o.Scope.Add("openid");
                o.Scope.Add("profile");
                o.Scope.Add("email");

                // Keep raw OIDC claim names (sub, iss, email, email_verified) and discard the IdP's tokens.
                o.MapInboundClaims = false;
                o.SaveTokens = false;
                o.GetClaimsFromUserInfoEndpoint = false;
                o.TokenValidationParameters.NameClaimType = "name";

                o.CorrelationCookie.SameSite = SameSiteMode.Lax;
                o.CorrelationCookie.SecurePolicy = securePolicy;
                o.NonceCookie.SameSite = SameSiteMode.Lax;
                o.NonceCookie.SecurePolicy = securePolicy;

                o.Events.OnRemoteFailure = ctx =>
                {
                    var logger = ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SsoAuthentication");
                    logger.LogWarning(ctx.Failure, "SSO remote authentication failed for provider {Provider}.", key);
                    ctx.Response.Redirect(SsoRedirects.ToFrontend(options.FrontendCallbackUrl!, "error", "sso_failed"));
                    ctx.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        }

        return auth;
    }
}

internal static class SsoRedirects
{
    public static string ToFrontend(string callbackUrl, string parameter, string value)
    {
        var separator = callbackUrl.Contains('?') ? '&' : '?';
        return $"{callbackUrl}{separator}{parameter}={Uri.EscapeDataString(value)}";
    }
}
