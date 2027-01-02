using System.Globalization;
using Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;

namespace multiverse_app;

public partial class MainPage : ContentPage
{
    private const string BaseUrl = "http://localhost:5234/";
    private bool _busy;

    public MainPage()
    {
        InitializeComponent();

        // Mixed content allow karein (sirf Android par asar karta hai)
        AppWebView.On<Microsoft.Maui.Controls.PlatformConfiguration.Android>()
            .SetMixedContentMode(MixedContentHandling.AlwaysAllow);

        AppWebView.Navigating += OnNavigating;

        // Source baad mein set hota hai, taaki user agent pehle lag jaye
        AppWebView.HandlerChanged += (s, e) =>
        {
#if ANDROID
            if (AppWebView.Handler?.PlatformView is Android.Webkit.WebView web)
            {
                var settings = web.Settings;
                settings.JavaScriptEnabled = true;
                settings.DomStorageEnabled = true;
                settings.UseWideViewPort = true;
                settings.LoadWithOverviewMode = true;
                settings.UserAgentString += " MultiverseApp";
            }
#elif IOS
            if (AppWebView.Handler?.PlatformView is WebKit.WKWebView web)
                web.CustomUserAgent = "Mozilla/5.0 (iPhone) Mobile MultiverseApp";
#endif
            if (AppWebView.Handler != null) AppWebView.Source = BaseUrl;
        };
    }

    private async void OnNavigating(object? sender, WebNavigatingEventArgs e)
    {
        var isGeo = e.Url.StartsWith("multiverse://geo");
        if (!isGeo && !e.Url.StartsWith("multiverse://punch")) return;
        e.Cancel = true;
        if (_busy) return;
        _busy = true;
        try
        {
            if (isGeo) await GeofenceLocationAsync();
            else await PunchAsync(e.Url.EndsWith("type=in") ? "in" : "out");
        }
        catch (FeatureNotEnabledException) { await ErrorAsync("Please turn on GPS and retry."); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex.ToString());
            var reason = $"{ex.GetType().Name}: {ex.Message}"
                .Replace("'", "").Replace("\\", "/").Replace("\r", " ").Replace("\n", " ");
            await ErrorAsync(reason);
        }
        finally { _busy = false; }
    }

    // Admin: geofence form mein current location bharta hai
    private async Task GeofenceLocationAsync()
    {
        if (await Permissions.RequestAsync<Permissions.LocationWhenInUse>() != PermissionStatus.Granted)
        {
            await ErrorAsync("Location permission is required. Allow it in Settings.");
            return;
        }
        var location = await Geolocation.Default.GetLastKnownLocationAsync();
        if (location?.Accuracy is not <= 50 ||
            DateTimeOffset.UtcNow - location.Timestamp > TimeSpan.FromSeconds(30))
        {
            location = await Geolocation.Default.GetLocationAsync(
                new GeolocationRequest(GeolocationAccuracy.High, TimeSpan.FromSeconds(15)));
        }
        if (location?.Accuracy == null || location.IsFromMockProvider)
        {
            await ErrorAsync("Location not found. Please retry.");
            return;
        }
        var c = CultureInfo.InvariantCulture;
        await AppWebView.EvaluateJavaScriptAsync(
            $"window.geoDone({location.Latitude.ToString(c)},{location.Longitude.ToString(c)},{location.Accuracy.Value.ToString(c)})");
    }

    private async Task PunchAsync(string type)
    {
        if (await Permissions.RequestAsync<Permissions.LocationWhenInUse>() != PermissionStatus.Granted)
        {
            await ErrorAsync("Location permission is required. Allow it in Settings.");
            return;
        }

        var selfie = "";
        if (type == "in")
        {
            if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
            {
                await ErrorAsync("Camera permission is required for selfie.");
                return;
            }
            // Front camera user ko switch karna pad sakta hai
            var photo = await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions
            {
                MaximumWidth = 800,
                MaximumHeight = 800,
                CompressionQuality = 60,
                RotateImage = true
            });
            if (photo == null)
            {
                await ErrorAsync("Selfie is required for punch in.");
                return;
            }
            using var stream = await photo.OpenReadAsync();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            selfie = Convert.ToBase64String(memory.ToArray());
        }

        // Location selfie ke baad, taaki fresh rahe
        var location = await Geolocation.Default.GetLocationAsync(
            new GeolocationRequest(GeolocationAccuracy.Best, TimeSpan.FromSeconds(20)));
        if (location?.Accuracy == null)
        {
            await ErrorAsync("Location not found. Please retry.");
            return;
        }
        if (location.IsFromMockProvider)
        {
            await ErrorAsync("Fake location detected. Turn off mock location apps.");
            return;
        }

        var c = CultureInfo.InvariantCulture;
        await AppWebView.EvaluateJavaScriptAsync(
            $"window.attDone('{type}',{location.Latitude.ToString(c)},{location.Longitude.ToString(c)},{location.Accuracy.Value.ToString(c)},'{selfie}')");
    }

    private Task ErrorAsync(string message) =>
        AppWebView.EvaluateJavaScriptAsync($"window.attError && window.attError('{message}'); window.geoError && window.geoError('{message}')");
}