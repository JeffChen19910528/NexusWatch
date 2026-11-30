using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NexusWatch.Core;
using NexusWatch.Monitoring;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

public sealed class WebhookSender(SecretProtector protector) : INotificationSender
{
    public ChannelType Type => ChannelType.Webhook;

    public async Task SendAsync(NotificationChannel channel, OutgoingNotification message, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            source = "NexusWatch",
            subject = message.Subject,
            notifications = message.Items.Select(i => new { i.AlertId, kind = i.Kind.ToString(), i.Subject, i.Body, i.CreatedAt }),
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectCallback = async (context, token) =>
            {
                var addresses = await System.Net.Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, token);
                var allowed = addresses.Where(a => !ProbeRunner.IsForbidden(a)).ToArray();
                if (allowed.Length == 0) throw new InvalidOperationException("Webhook target is a disallowed address.");
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                try { await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, token); }
                catch { socket.Dispose(); throw; }
                return new NetworkStream(socket, ownsSocket: true);
            },
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        using var request = new HttpRequestMessage(HttpMethod.Post, channel.Target)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        if (protector.Unprotect(channel.ProtectedSecret) is { } secret)
            request.Headers.Add("X-NexusWatch-Signature", "sha256=" + Sign(secret, payload));
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }

    public static string Sign(string secret, string payload) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
}
