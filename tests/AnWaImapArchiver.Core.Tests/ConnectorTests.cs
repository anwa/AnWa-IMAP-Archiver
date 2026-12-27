using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using AnWaImapArchiver.Core.Mail;

namespace AnWaImapArchiver.Core.Tests;

public sealed class ConnectorTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Wrong_password_gives_a_clear_message()
    {
        using var server = new FakeImapServer();

        MailException error = await Assert.ThrowsAsync<MailException>(() => new ImapConnector().ConnectAsync(TestArchive.AccountFor(server), "wrong", Cancellation));

        Assert.StartsWith("Die Anmeldung wurde abgelehnt", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreachable_server_gives_a_clear_message()
    {
        MailAccount account;
        using (var server = new FakeImapServer())
        {
            account = TestArchive.AccountFor(server);
        }

        MailException error = await Assert.ThrowsAsync<MailException>(() => new ImapConnector().ConnectAsync(account, "x", Cancellation));

        Assert.StartsWith("Der Server ist nicht erreichbar", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Untrusted_certificate_is_refused_unless_its_ca_is_given_or_the_check_is_off()
    {
        using X509Certificate2 ca = CreateCa();
        using X509Certificate2 valid = CreateServerCertificate(ca, "127.0.0.1");
        using X509Certificate2 otherHost = CreateServerCertificate(ca, "other.example.org");
        string caFile = Path.Combine(Path.GetTempPath(), $"anwa-ca-{Guid.NewGuid():N}.pem");
        await File.WriteAllTextAsync(caFile, ca.ExportCertificatePem(), Cancellation);
        try
        {
            Assert.False(await CanConnectAsync(valid, a => a));
            Assert.True(await CanConnectAsync(valid, a => a with { CaCertificatePath = caFile }));
            Assert.False(await CanConnectAsync(otherHost, a => a with { CaCertificatePath = caFile }));
            Assert.True(await CanConnectAsync(otherHost, a => a with { VerifyCertificate = false }));
        }
        finally
        {
            File.Delete(caFile);
        }
    }

    [Theory]
    [InlineData("Spam", FolderRole.Junk)]
    [InlineData("Papierkorb", FolderRole.Trash)]
    [InlineData("Gelöschte Elemente", FolderRole.Trash)]
    [InlineData("Rechnungen", FolderRole.None)]
    public void Folder_role_falls_back_to_the_name(string name, FolderRole role) => Assert.Equal(role, FolderSelection.RoleFromName(name));

    private static async Task<bool> CanConnectAsync(X509Certificate2 certificate, Func<MailAccount, MailAccount> change)
    {
        using var server = new FakeImapServer(certificate);
        MailAccount account = change(TestArchive.AccountFor(server) with { Security = ConnectionSecurity.Tls });
        try
        {
            await using IMailConnection connection = await new ImapConnector().ConnectAsync(account, FakeImapServer.Password, Cancellation);
            return true;
        }
        catch (MailException ex)
        {
            Assert.StartsWith("Die sichere Verbindung ist fehlgeschlagen", ex.Message, StringComparison.Ordinal);
            return false;
        }
    }

    private static X509Certificate2 CreateCa()
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Test CA", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static X509Certificate2 CreateServerCertificate(X509Certificate2 ca, string host)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        if (IPAddress.TryParse(host, out IPAddress? address))
        {
            names.AddIpAddress(address);
        }
        else
        {
            names.AddDnsName(host);
        }

        request.CertificateExtensions.Add(names.Build());
        using X509Certificate2 certificate = request.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10), RandomNumberGenerator.GetBytes(8));
        using X509Certificate2 withKey = certificate.CopyWithPrivateKey(key);

        // Windows needs a key it can store for a TLS server.
        return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12), null);
    }
}
