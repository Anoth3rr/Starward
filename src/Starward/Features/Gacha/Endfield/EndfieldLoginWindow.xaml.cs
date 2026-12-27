using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Web.WebView2.Core;
using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Vanara.PInvoke;

namespace Starward.Features.Gacha.Endfield;

public sealed partial class EndfieldLoginWindow : WindowBase
{
    private const string LoginUrlCN = "https://user.hypergryph.com/";

    private const string InjectScript = """
        (function () {
            if (window.__starwardHgHooked) return;
            window.__starwardHgHooked = true;
            var sent = false;
            function sendToken(token) {
                if (sent || !token) return;
                sent = true;
                try {
                    window.chrome.webview.postMessage(JSON.stringify({ type: 'hg_token', token: token }));
                } catch (e) {}
            }

            var origOpen = XMLHttpRequest.prototype.open;
            var origSend = XMLHttpRequest.prototype.send;
            XMLHttpRequest.prototype.open = function (method, url) {
                this._swUrl = url;
                return origOpen.apply(this, arguments);
            };
            XMLHttpRequest.prototype.send = function () {
                this.addEventListener('load', function () {
                    try {
                        if (this._swUrl && String(this._swUrl).indexOf('as.hypergryph.com/user/auth') !== -1) {
                            var res = JSON.parse(this.responseText);
                            if (res && res.status === 0 && res.data && res.data.token) {
                                sendToken(res.data.token);
                            }
                        }
                    } catch (e) {}
                });
                return origSend.apply(this, arguments);
            };

            var origFetch = window.fetch;
            window.fetch = async function () {
                var response = await origFetch.apply(this, arguments);
                try {
                    if (response && response.url && response.url.indexOf('as.hypergryph.com/user/auth') !== -1) {
                        var clone = response.clone();
                        clone.json().then(function (data) {
                            if (data && data.status === 0 && data.data && data.data.token) {
                                sendToken(data.data.token);
                            }
                        }).catch(function () {});
                    }
                } catch (e) {}
                return response;
            };

            var timer = setInterval(function () {
                if (sent) {
                    clearInterval(timer);
                    return;
                }
                fetch('https://web-api.hypergryph.com/account/info/hg', {
                    method: 'GET',
                    credentials: 'include'
                })
                .then(function (r) { return r.json(); })
                .then(function (data) {
                    if (data && data.code === 0 && data.data && data.data.content) {
                        sendToken(data.data.content);
                        clearInterval(timer);
                    }
                })
                .catch(function () {});
            }, 1500);
        })();
        """;

    public nint ParentWindowHandle { get; set; }

    private TaskCompletionSource<string?>? _tcs;

    public EndfieldLoginWindow()
    {
        this.InitializeComponent();
        Title = "登录鹰角通行证";
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        RootGrid.RequestedTheme = ShouldAppsUseDarkMode() ? ElementTheme.Dark : ElementTheme.Light;
        AdaptTitleBarButtonColorToActuallTheme();
        this.Closed += EndfieldLoginWindow_Closed;
    }

    public async Task<string?> LoginAsync()
    {
        try
        {
            _tcs = new TaskCompletionSource<string?>();
            if (ParentWindowHandle != 0)
            {
                User32.SetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_HWNDPARENT, ParentWindowHandle);
            }
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsModal = true;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
            }
            CenterInScreen(540, 760);
            base.Activate();
            return await _tcs.Task;
        }
        finally
        {
            Close();
        }
    }

    private void EndfieldLoginWindow_Closed(object sender, WindowEventArgs args)
    {
        _tcs?.TrySetResult(null);
    }

    private async void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await WebView_Login.EnsureCoreWebView2Async();
            WebView_Login.CoreWebView2.Settings.IsWebMessageEnabled = true;
            WebView_Login.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
            await WebView_Login.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(InjectScript);
            WebView_Login.CoreWebView2.Navigate(LoginUrlCN);
        }
        catch (Exception ex)
        {
            _tcs?.TrySetException(ex);
        }
    }

    private void CoreWebView2_WebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            string? raw = args.TryGetWebMessageAsString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }
            var node = JsonNode.Parse(raw);
            if (string.Equals(node?["type"]?.GetValue<string>(), "hg_token", StringComparison.Ordinal))
            {
                string? token = node?["token"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(token))
                {
                    _tcs?.TrySetResult(token);
                }
            }
        }
        catch
        {
        }
    }

    private async void Button_ClearSession_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await WebView_Login.EnsureCoreWebView2Async();
            var cookieManager = WebView_Login.CoreWebView2.CookieManager;
            var cookies = await cookieManager.GetCookiesAsync("https://hypergryph.com");
            foreach (var c in cookies)
            {
                cookieManager.DeleteCookie(c);
            }
            var userCookies = await cookieManager.GetCookiesAsync(LoginUrlCN);
            foreach (var c in userCookies)
            {
                cookieManager.DeleteCookie(c);
            }
            WebView_Login.CoreWebView2.Navigate(LoginUrlCN);
        }
        catch
        {
        }
    }
}
