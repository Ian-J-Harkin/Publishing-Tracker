using PublishingTracker.Application.Common.Dtos;

namespace PublishingTracker.Application.Interfaces;

/// <summary>
/// Holds a freshly issued <see cref="AuthResponse"/> under a short-lived, single-use code so the
/// SSO callback can redirect to the UI without putting the JWT in a URL.
/// </summary>
public interface ISsoCodeStore
{
    /// <summary>Stores the response and returns an opaque, URL-safe code.</summary>
    string Issue(AuthResponse response);

    /// <summary>Atomically redeems a code. Returns false if the code is unknown, expired or already used.</summary>
    bool TryRedeem(string code, out AuthResponse? response);
}
