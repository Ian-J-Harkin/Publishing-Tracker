using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace PublishingTracker.Api.Sso;

/// <summary>Bound from the <c>Sso</c> configuration section. See docs/Phase-7-SSO-Federated-Login.md.</summary>
public sealed partial class SsoOptions
{
    public const string SectionName = "Sso";

    /// <summary>Absolute URL of the UI route that receives <c>?code=</c> / <c>?error=</c>.</summary>
    public string? FrontendCallbackUrl { get; set; }

    /// <summary>
    /// Absolute URL of the profile page, used to return from an account-linking round trip
    /// (Step 7.3). Defaults to <c>/profile</c> on <see cref="FrontendCallbackUrl"/>'s origin when unset.
    /// </summary>
    public string? FrontendProfileUrl { get; set; }

    public string ResolvedFrontendProfileUrl =>
        FrontendProfileUrl ?? new Uri(new Uri(FrontendCallbackUrl!), "/profile").ToString();

    public Dictionary<string, SsoProviderOptions> Providers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<KeyValuePair<string, SsoProviderOptions>> EnabledProviders =>
        Providers.Where(p => p.Value.IsConfigured).OrderBy(p => p.Key, StringComparer.Ordinal);

    public bool TryGetEnabled(string provider, [NotNullWhen(true)] out string? key, [NotNullWhen(true)] out SsoProviderOptions? options)
    {
        key = null;
        options = null;
        if (string.IsNullOrEmpty(provider))
            return false;

        foreach (var (k, v) in EnabledProviders)
        {
            if (string.Equals(k, provider, StringComparison.OrdinalIgnoreCase))
            {
                key = k;
                options = v;
                return true;
            }
        }
        return false;
    }

    /// <summary>Returns configuration errors; an empty list means the options are valid.</summary>
    public IReadOnlyList<string> Validate(bool isDevelopmentOrTesting)
    {
        var errors = new List<string>();

        foreach (var (key, provider) in Providers)
        {
            if (!provider.IsConfigured)
            {
                if (provider.IsPartiallyConfigured)
                    errors.Add($"Sso:Providers:{key} is partially configured. Authority, ClientId and ClientSecret must all be set (or all left empty to disable it).");
                continue;
            }

            if (!ProviderKeyPattern().IsMatch(key))
                errors.Add($"Sso:Providers key '{key}' is invalid. Keys must match ^[a-z0-9-]{{1,32}}$.");

            if (!IsAllowedUrl(provider.Authority, allowHttp: false))
                errors.Add($"Sso:Providers:{key}:Authority must be an absolute HTTPS URL.");
        }

        if (EnabledProviders.Any() && !IsAllowedUrl(FrontendCallbackUrl, isDevelopmentOrTesting))
            errors.Add(isDevelopmentOrTesting
                ? "Sso:FrontendCallbackUrl must be an absolute http(s) URL when any SSO provider is enabled."
                : "Sso:FrontendCallbackUrl must be an absolute HTTPS URL when any SSO provider is enabled.");

        if (FrontendProfileUrl is not null && !IsAllowedUrl(FrontendProfileUrl, isDevelopmentOrTesting))
            errors.Add(isDevelopmentOrTesting
                ? "Sso:FrontendProfileUrl must be an absolute http(s) URL when set."
                : "Sso:FrontendProfileUrl must be an absolute HTTPS URL when set.");

        return errors;
    }

    private static bool IsAllowedUrl(string? value, bool allowHttp) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.UserInfo.Length == 0 &&
        uri.Fragment.Length == 0 &&
        (uri.Scheme == Uri.UriSchemeHttps || (allowHttp && uri.Scheme == Uri.UriSchemeHttp));

    [GeneratedRegex("^[a-z0-9-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex ProviderKeyPattern();
}

public sealed class SsoProviderOptions
{
    public string? DisplayName { get; set; }
    public string? Authority { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Link to an existing account by email when the IdP asserts <c>email_verified</c>. Off by default (see nOAuth).</summary>
    public bool AllowEmailLinking { get; set; }

    /// <summary>Create a new account for an unknown identity.</summary>
    public bool AllowSignup { get; set; } = true;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Authority) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    internal bool IsPartiallyConfigured =>
        !IsConfigured &&
        (!string.IsNullOrWhiteSpace(Authority) || !string.IsNullOrWhiteSpace(ClientId) || !string.IsNullOrWhiteSpace(ClientSecret));
}
