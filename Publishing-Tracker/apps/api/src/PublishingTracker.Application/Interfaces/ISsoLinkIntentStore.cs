namespace PublishingTracker.Application.Interfaces;

/// <summary>
/// Holds a signed-in user's id under a short-lived, single-use code so the profile page can start
/// an SSO "link this provider to my account" round trip without putting the JWT in a URL.
/// </summary>
public interface ISsoLinkIntentStore
{
    /// <summary>Stores the user id and returns an opaque, URL-safe code.</summary>
    string Issue(int userId);

    /// <summary>Atomically redeems a code. Returns false if the code is unknown, expired or already used.</summary>
    bool TryRedeem(string code, out int userId);
}
