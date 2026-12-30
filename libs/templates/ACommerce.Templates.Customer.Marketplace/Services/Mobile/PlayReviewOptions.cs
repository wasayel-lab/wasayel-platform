using System.Security.Cryptography;
using System.Text;
using ACommerce.Kit.Auth;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

public sealed class PlayReviewOptions
{
    public const string Section = "PlayReview";
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string FullName { get; set; } = "مراجع Google Play";

    public bool Enabled => EmailAddress.IsValid(EmailAddress.Normalize(Email))
                           && !string.IsNullOrEmpty(Password);

    public bool Matches(string? email, string? password)
    {
        if (!Enabled || string.IsNullOrEmpty(password)) return false;
        var normalized = EmailAddress.Normalize(email ?? "");
        var expectedEmail = EmailAddress.Normalize(Email);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(Password));
        var passwordOk = CryptographicOperations.FixedTimeEquals(digest, expected);
        return string.Equals(normalized, expectedEmail, StringComparison.Ordinal) && passwordOk;
    }
}
