namespace Ovi.Api.Data;

/// <summary>One way to sign in to an account. An account has one for each provider identity that opens it.</summary>
public class UserLogin
{
    /// <summary>"google" or "github".</summary>
    public required string Provider { get; set; }

    /// <summary>The provider's stable id for this person (Google's "sub", GitHub's numeric id).</summary>
    public required string ProviderKey { get; set; }

    public int UserId { get; set; }

    /// <summary>The email this provider gave at the last sign-in, in lowercase so that two providers' copies compare equal.</summary>
    public string? Email { get; set; }

    /// <summary>True only when the provider confirmed the person owns <see cref="Email"/>. Accounts are only ever joined on a confirmed email.</summary>
    public bool EmailVerified { get; set; }
}
