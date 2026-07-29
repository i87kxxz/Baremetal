using Baremetal.Shared.Secrets;

namespace Baremetal.Shared.Tests;

public class SecretRedactionTests
{
    [Theory]
    [InlineData("password=hunter2", "hunter2")]
    [InlineData("PASSWORD: hunter2", "hunter2")]
    [InlineData("secret=abc123", "abc123")]
    [InlineData("credential = top-secret", "top-secret")]
    [InlineData("""{"password":"hunter2"}""", "hunter2")]
    public void Redact_RemovesSecretValues(string input, string secret)
    {
        var redacted = SecretRedaction.Redact(input);
        Assert.DoesNotContain(secret, redacted);
        Assert.Contains("***", redacted);
    }

    [Fact]
    public void Redact_LeavesNonSecretText()
    {
        const string input = "Applying image kind=synthetic index=1";
        Assert.Equal(input, SecretRedaction.Redact(input));
    }

    [Fact]
    public void Redact_NullOrEmpty_IsSafe()
    {
        Assert.Equal(string.Empty, SecretRedaction.Redact(null));
        Assert.Equal(string.Empty, SecretRedaction.Redact(string.Empty));
    }
}
