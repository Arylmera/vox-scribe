using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VoxScribe.App.Controls;
using VoxScribe.App.Design;
using VoxScribe.Core;

namespace VoxScribe.App.Views.Settings;

/// <summary>
/// The TEST CONNECTION row: button, lamp and verdict, reading its endpoint fresh on each
/// click so both the transcription and cleanup sections share one implementation.
/// </summary>
internal static class ConnectionTester
{
    /// <summary>
    /// How long to wait for the gateway before calling it unreachable.
    /// </summary>
    /// <remarks>
    /// One constant, used for both the timeout and the message that reports it — they were
    /// two separate literals, which is how a message ends up quoting a number the code no
    /// longer uses.
    /// </remarks>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);

    /// <summary>Builds the row.</summary>
    /// <param name="read">Supplies the current settings.</param>
    /// <param name="without">What happens with no endpoint: "transcription is local".</param>
    public static StackPanel Build(Func<(string? Endpoint, string Model, string? Key)> read, string without)
    {
        var lamp = new Lamp { VerticalAlignment = VerticalAlignment.Center };
        var status = Panels.Note("Not tested yet.");
        status.VerticalAlignment = VerticalAlignment.Center;

        var test = new TransportKey { Content = "TEST CONNECTION" };
        test.Click += async (_, _) =>
        {
            // Clicking steals focus from the field being edited, so its LostFocus save has
            // already run — the settings are current by the time we read them here.
            test.IsEnabled = false;
            lamp.IsLit = false;
            status.Text = "Testing…";
            var (endpoint, model, key) = read();
            var (ok, message) = await TestConnectionAsync(endpoint, model, key, without);
            lamp.IsLit = true;
            lamp.LampColor = ok ? Tokens.Colors.Positive : Tokens.Colors.Caution;
            status.Text = message;
            test.IsEnabled = true;
        };

        var save = new TransportKey { Content = "SAVE" };
        save.Click += async (_, _) =>
        {
            // Force LostFocus on any active field to trigger its onCommit handler
            save.Focus();

            // Says so briefly, then reverts: a verdict that stays put reads as the
            // result of the next test that has not run yet.
            status.Text = "Saved.";
            status.Foreground = new SolidColorBrush(Tokens.Colors.Positive);

            await Task.Delay(Tokens.Motion.StatusHold);
            status.Text = "Not tested yet.";
            status.Foreground = new SolidColorBrush(Tokens.Colors.InkSecondary);
        };

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Tokens.Space.Snug,
            Children = { test, save, lamp, status },
        };
    }

    /// <summary>
    /// Probes the gateway's <c>/models</c> listing — reachability and auth in one round
    /// trip, plus a check that the configured model is actually routed there.
    /// </summary>
    private static async Task<(bool Ok, string Message)> TestConnectionAsync(
        string? endpoint, string model, string? apiKey, string without)
    {
        if (string.IsNullOrEmpty(endpoint))
            return (false, $"No endpoint configured — {without}.");
        if (EndpointAddress.Complete(endpoint) is not { } address)
            return (false, "That is not a web address — it looks like http://192.168.1.100:4000/v1.");

        try
        {
            using var http = new HttpClient { Timeout = ProbeTimeout };
            if (!string.IsNullOrEmpty(apiKey))
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            var started = Stopwatch.GetTimestamp();
            using var response = await http.GetAsync(address.TrimEnd('/') + "/models");
            var elapsed = Stopwatch.GetElapsedTime(started);

            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                return (false, "Reached the server, but the API key was rejected.");
            if (!response.IsSuccessStatusCode)
                return (false, $"Server answered {(int)response.StatusCode} {response.ReasonPhrase}.");

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var listed = json.RootElement.TryGetProperty("data", out var data)
                && data.ValueKind == JsonValueKind.Array
                && data.EnumerateArray().Any(m =>
                    m.TryGetProperty("id", out var id) && id.GetString() == model);

            return listed
                ? (true, $"Connected — model “{model}” available ({elapsed.TotalMilliseconds:F0} ms).")
                : (true, $"Connected ({elapsed.TotalMilliseconds:F0} ms), but “{model}” is not "
                       + "in the server's model list — check the model name.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException or JsonException)
        {
            return (false, e is TaskCanceledException
                ? $"No answer within {ProbeTimeout.TotalSeconds:F0} s — server unreachable?"
                : $"Connection failed: {e.Message}");
        }
    }
}
