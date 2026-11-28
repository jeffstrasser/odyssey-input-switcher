using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ConnectedDisplayInputSelector;

internal sealed class WebUiHost : UserControl
{
    private readonly WebView2 view = new() { Dock = DockStyle.Fill };
    internal event Action<WebUiCommand>? CommandReceived;
    internal event Action<Exception>? Failed;

    internal WebUiHost() => Controls.Add(view);

    internal async Task InitializeAsync(string userDataDirectory)
    {
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataDirectory);
        await view.EnsureCoreWebView2Async(environment);
        var core = view.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.NavigationStarting += (_, e) =>
        {
            if (!string.Equals(e.Uri, WebUiBridge.PageUrl, StringComparison.Ordinal))
                e.Cancel = true;
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (!e.IsSuccess)
                Failed?.Invoke(new InvalidOperationException("The bundled UI could not be loaded: " + e.WebErrorStatus));
        };
        core.ProcessFailed += (_, e) =>
            Failed?.Invoke(new InvalidOperationException("The UI process failed: " + e.ProcessFailedKind));
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            string? resource = e.Request.Uri switch
            {
                WebUiBridge.PageUrl => "index.html",
                "https://app.connected-display.local/app.css" => "app.css",
                "https://app.connected-display.local/app.js" => "app.js",
                _ => null
            };
            if (resource is null || e.Request.Method != "GET")
            {
                e.Response = environment.CreateWebResourceResponse(
                    new MemoryStream(), 403, "Forbidden", "Cache-Control: no-store\r\n");
                return;
            }
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
                "ConnectedDisplayInputSelector.web." + resource)
                ?? throw new InvalidOperationException("The bundled UI resource is missing: " + resource);
            string contentType = resource.EndsWith(".html", StringComparison.Ordinal) ? "text/html"
                : resource.EndsWith(".css", StringComparison.Ordinal) ? "text/css" : "text/javascript";
            e.Response = environment.CreateWebResourceResponse(stream, 200, "OK",
                $"Content-Type: {contentType}; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n");
        };
        core.WebMessageReceived += (_, e) =>
        {
            try { CommandReceived?.Invoke(WebUiBridge.Parse(e.Source, e.WebMessageAsJson)); }
            catch (InvalidOperationException error) { Failed?.Invoke(error); }
        };
        core.Navigate(WebUiBridge.PageUrl);
    }

    internal void SendState<T>(T state)
    {
        if (view.CoreWebView2 is not null)
            view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(state,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
}
