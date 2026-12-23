using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.Core.Alerts;

namespace SpaceDeck.App.Services;

/// <summary>
/// Sends alerts to a phone through ntfy (https://ntfy.sh, or a self-hosted server): a plain HTTP POST to
/// <c>server/topic</c>; the ntfy app subscribed to the topic shows it. Opt-in: alert text leaves the PC.
/// </summary>
public sealed class NtfyService : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly CancellationTokenSource _closing = new();
    private DateTime? _lastSent;
    private (DateTime Time, string Text)? _lastError;

    public NtfyService(AppSettings settings)
    {
        _settings = settings;
    }

    public NtfySettings Settings => _settings.Ntfy;

    /// <summary>The switch, on the Alerts page as well as with the phone's settings.</summary>
    public bool IsEnabled
    {
        get => Settings.Enabled;
        set
        {
            Settings.Enabled = value;
            _settings.Save();
            RefreshStatus();
        }
    }

    /// <summary>How phone alerts are doing (the Alerts page): off, last sent, or why the last one didn't go out.</summary>
    public string StatusText
    {
        get
        {
            if (!IsEnabled)
            {
                return Themes.SkinManager.NewLook ? "Phone alerts are off. They come through ntfy, a free app for Android and iPhone."
                    : "Phone alerts are off. Turn them on in Settings, under Phone notifications.";
            }

            var sent = _lastSent is { } at ? $"Last phone alert sent at {Appearance.Time(at)}." : null;
            return _lastError is { } error
                ? $"The phone alert at {Appearance.Time(error.Time)} was not sent: {error.Text}{(sent is null ? "" : " " + sent)}"
                : sent ?? "Phone alerts are on. None sent since SpaceDeck started.";
        }
    }

    /// <summary>Phone alerts are on and the last one didn't go out.</summary>
    public bool HasFailed => IsEnabled && _lastError is not null;

    /// <summary>The topic's web address (also what the phone app subscribes to).</summary>
    public string TopicUrl => $"{Settings.Server.TrimEnd('/')}/{Uri.EscapeDataString(Settings.Topic)}";

    private void RefreshStatus()
    {
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasFailed));
    }

    /// <summary>
    /// Sends if enabled, trying again when that can help; never throws. The outcome is in <see cref="StatusText"/> and
    /// returned (null = sent or off). <paramref name="force"/>: the Settings test button, sent once. <paramref name="repeat"/>:
    /// a reminder of what the phone already showed, so priority high, not urgent. Call on the UI thread.
    /// </summary>
    public async Task<string?> PublishAsync(string title, string message, bool critical, bool force = false, bool repeat = false)
    {
        if (!force && !Settings.Enabled)
        {
            return null;
        }

        for (var attempt = 0; ; attempt++)
        {
            var (error, retry) = await SendAsync(title, message, critical, repeat);
            if (_closing.IsCancellationRequested)
            {
                return error;
            }

            // Shown after the first failure already, not only once every try has failed.
            if (error is null)
            {
                _lastSent = DateTime.Now;
                _lastError = null;
            }
            else
            {
                _lastError = (DateTime.Now, error);
            }

            RefreshStatus();
            if (error is null || !retry || force || attempt >= PhoneRetry.Delays.Count)
            {
                return error;
            }

            try
            {
                await Task.Delay(PhoneRetry.Delays[attempt], _closing.Token);
            }
            catch (OperationCanceledException)
            {
                return error;
            }

            if (!Settings.Enabled)
            {
                return error; // switched off meanwhile
            }
        }
    }

    public void Dispose()
    {
        _closing.Cancel();
        _http.Dispose();
        _closing.Dispose(); // a send still under way only asks whether it was cancelled
    }

    private async Task<(string? Error, bool Retry)> SendAsync(string title, string message, bool critical, bool repeat)
    {
        if (string.IsNullOrWhiteSpace(Settings.Topic) || !Uri.TryCreate(TopicUrl, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
        {
            return ("Set a server address (https://…) and a topic.", false);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            // ntfy turns bodies over 4 KB into attachments: keep it a message.
            Content = new StringContent(message.Length > 3500 ? message[..3500] + "…" : message, Encoding.UTF8, "text/plain"),
        };

        // Header values must be ASCII-safe: ntfy reads RFC 2047 encoded titles.
        request.Headers.TryAddWithoutValidation("Title", $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(title))}?=");
        request.Headers.TryAddWithoutValidation("Priority", critical && !repeat ? "urgent" : "high");
        request.Headers.TryAddWithoutValidation("Tags", critical ? "rotating_light" : "warning");
        if (!string.IsNullOrWhiteSpace(Settings.AccessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Settings.AccessToken.Trim());
        }

        try
        {
            using var response = await _http.SendAsync(request).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            return response.IsSuccessStatusCode
                ? (null, false)
                : ($"ntfy answered {status} {response.ReasonPhrase}.", PhoneRetry.IsWorthwhile(status));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return ($"Couldn't reach {url.Host}: {ex.Message}", PhoneRetry.IsWorthwhile(null));
        }
    }
}
