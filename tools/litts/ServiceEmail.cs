using System.Globalization;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Gmail.v1;
using Google.Apis.Gmail.v1.Data;
using Google.Apis.Services;
using Google.Apis.Upload;
using Google.Apis.Util.Store;
using MimeKit;

namespace LitTS;

internal static class ServiceEmail
{
    private static readonly string Settings = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Liturgist", "Gmail");
    private static string ClientPath => Path.Combine(Settings, "client.json");
    private const string ClientResource = "LitTS.gmail-client.json";
    public static bool Configured => File.Exists(ClientPath) ||
        typeof(ServiceEmail).Assembly.GetManifestResourceNames().Contains(ClientResource);

    private static async Task<UserCredential> SignIn(CancellationToken token)
    {
        using var stream = File.Exists(ClientPath) ? File.OpenRead(ClientPath) :
            typeof(ServiceEmail).Assembly.GetManifestResourceStream(ClientResource)
            ?? throw new InvalidOperationException("Gmail needs a Desktop OAuth client.");
        var client = GoogleClientSecrets.FromStream(stream).Secrets;
        var cache = new FileDataStore(Settings, true);
        const string user = "planner";
        try
        {
            var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(client,
                [GmailService.Scope.GmailCompose], user, token, cache);
            // Resolve a cached session before starting the attachment upload.
            await credential.GetAccessTokenForRequestAsync(cancellationToken: token);
            return credential;
        }
        catch (TokenResponseException error) when (error.Error.Error == "invalid_grant")
        {
            // A revoked refresh token requires a new browser sign-in.
            await cache.DeleteAsync<TokenResponse>(user);
            return await GoogleWebAuthorizationBroker.AuthorizeAsync(client,
                [GmailService.Scope.GmailCompose], user, token, cache);
        }
    }

    public static void Configure(string path)
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
        if (!document.RootElement.TryGetProperty("installed", out var installed) ||
            !installed.TryGetProperty("client_id", out var id) ||
            id.GetString()?.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) != true ||
            string.IsNullOrWhiteSpace(GoogleClientSecrets.FromFile(path).Secrets.ClientSecret))
            throw new InvalidDataException("Choose a Google OAuth Desktop app JSON file.");
        Directory.CreateDirectory(Settings);
        File.Copy(path, ClientPath, false);
    }

    public static string Body(Service service)
    {
        var date = service.ServiceDate.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
        var lines = new List<string> { $"These are the songs for {service.ServiceName} ({date}).", "" };
        var helpers = new List<string>();
        var number = 1;
        foreach (var item in service.Items)
        {
            if (item.Type == "placeholder" || string.IsNullOrWhiteSpace(item.Number)) continue;
            var song = $"{item.Number} - {item.Title ?? item.Label ?? item.Number}";
            if (item.Type is "liturgy" or "helper" or "template")
                helpers.Add("* " + song);
            else
                lines.Add($"{number++:D2}. {song}");
        }
        if (helpers.Count > 0)
        {
            if (number > 1) lines.Add("");
            lines.Add("Helper Songs");
            lines.AddRange(helpers);
        }
        return string.Join("\n", lines);
    }

    public static async Task Send(Service service, string archive, string[] recipients, string messageText, CancellationToken token)
    {
        using var message = new MimeMessage();
        foreach (var address in recipients)
        {
            if (string.IsNullOrWhiteSpace(address) || address.Contains('\r') || address.Contains('\n') ||
                !MailboxAddress.TryParse(address, out var mailbox) || string.IsNullOrEmpty(mailbox.Domain))
                throw new InvalidDataException("Use an email address or Name <address@example.com> in APP/DATA/email.json.");
            message.To.Add(mailbox);
        }
        var credential = await SignIn(token);
        var date = service.ServiceDate.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
        var body = new BodyBuilder { TextBody = messageText };
        await body.Attachments.AddAsync(archive, new ContentType("application", "zip"), token);
        message.Subject = $"Service Songs: {service.ServiceName} ({date})";
        message.Body = body.ToMessageBody();
        using var stream = new MemoryStream();
        await message.WriteToAsync(stream, token);
        stream.Position = 0;

        using var gmail = new GmailService(new BaseClientService.Initializer
        {
            ApplicationName = "LitTS", HttpClientInitializer = credential
        });
        var request = gmail.Users.Messages.Send(new Message(), "me", stream, "message/rfc822");
        var progress = await request.UploadAsync(token);
        if (progress.Status != UploadStatus.Completed)
            throw progress.Exception ?? new IOException("Gmail did not confirm delivery. Check Sent before retrying.");
    }
}
