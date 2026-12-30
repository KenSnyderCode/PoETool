using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PoETool;

/// The trade site in a window of our own, for travelling to a seller's hideout with one click, and for searches the site
/// refuses without a login. That takes the player's
/// login, which only this browser has: it keeps it in its own folder on this PC, and nothing here reads or copies it.
/// For each click of the player's it opens the seller's offer and presses the site's own button on it, once. When
/// anything is not as expected, it shows the page and leaves the rest to the player.
class TradeBrowser : Form
{
    private const string Host = "www.pathofexile.com", SignInPage = "https://" + Host + "/login", TradePage = "https://" + Host + "/trade2";
    /// Not next to the program, so a copy of the program's folder never has someone's login in it.
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PoETool", "browser");
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15), Answer = TimeSpan.FromSeconds(6), Late = TimeSpan.FromSeconds(5);

    private readonly string folder;
    private WebView2? web;
    private Task<bool>? starting;
    private bool shown, busy, signing;
    /// One thing at a time: a search needs the page that travelling leaves.
    private readonly SemaphoreSlim turn = new(1);
    private int asks;
    /// What the site said to the press of its button: null until it did.
    private TaskCompletionSource<(int Status, string Problem)>? answered;

    /// For tests: gets every request in place of the internet.
    public Action<CoreWebView2, CoreWebView2WebResourceRequestedEventArgs>? Pretend;
    public bool IsShown => shown;
    /// Why the page was shown the last time; empty when it travelled.
    public string Reason { get; private set; } = "";
    /// Also for tests: never on the screen.
    public bool StaysAway;
    protected override bool ShowWithoutActivation => !shown || StaysAway;

    public TradeBrowser(string? instead = null)
    {
        folder = instead ?? Folder;
        Text = "Path of Exile trade - PoETool";
        Icon = Installation.Icon;
        BackColor = Color.FromArgb(18, 16, 14);
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = Away;
    }

    // The page only loads all of itself when it counts as visible, so while it works it is beside the screens.
    private static Rectangle Away => new(-20000, 0, 1280, 900);

    public static bool HasLogin => Directory.Exists(Folder);

    /// False when Windows has no WebView2, the browser part of Edge.
    private Task<bool> Start() => starting ??= Begin();

    private async Task<bool> Begin()
    {
        try
        {
            var made = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(made);
            if (!Visible) Show();
            await made.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, folder));
            var core = made.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            if (Pretend is not null)
            {
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (_, e) => Pretend(core, e);
            }
            // One window is enough, also when signing in with another account opens a new one.
            core.NewWindowRequested += (_, e) => { e.Handled = true; if (e.Uri.StartsWith("https://")) core.Navigate(e.Uri); };
            // Whoever types a password should see where.
            core.SourceChanged += (_, _) => Text = (Uri.TryCreate(core.Source, UriKind.Absolute, out var at) ? at.Host : "") + (signing ? " - sign in, then close this window" : "") + " - PoETool";
            core.WebResourceResponseReceived += async (_, e) =>
            {
                if (answered is null || e.Request.Method != "POST" || !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var to)) return;
                if (to.Host == Host && to.AbsolutePath.StartsWith("/api/trade2/") && !to.AbsolutePath.StartsWith("/api/trade2/search")) 
                {
                    var (waiting, status, problem) = (answered, e.Response.StatusCode, "");
                    // Only what the site gives as the reason.
                    if (status is < 200 or >= 300)
                        try
                        {
                            using var text = new StreamReader(await e.Response.GetContentAsync());
                            problem = JsonNode.Parse(await text.ReadToEndAsync())?["error"]?["message"]?.GetValue<string>() ?? "";
                        }
                        catch (Exception x) when (x is JsonException or InvalidOperationException or IOException or ArgumentException or System.Runtime.InteropServices.COMException) { }
                    waiting.TrySetResult((status, problem));
                }
            };
            web = made;
            return true;
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            starting = null;
            Controls.Clear();
            Rest();
            return false;
        }
    }

    /// Null when it worked, otherwise what to tell the player.
    public async Task<string?> SignIn()
    {
        if (!await Start()) return "The built-in browser could not start. It needs Microsoft Edge WebView2, which is part of Windows 11.";
        signing = true;
        web!.CoreWebView2.Resume();
        web.CoreWebView2.Navigate(SignInPage);
        Present();
        return null;
    }

    /// Travels to the hideout where this offer is. Null when the site agreed or the player has the page in front of
    /// them now, otherwise what to tell them.
    public async Task<string?> Travel(string page, string offer)
    {
        if (busy) return null;
        busy = true;
        await turn.WaitAsync();
        try
        {
            if (!await Start())
            {
                CraftOfExile.OpenLink(page);
                return "The built-in browser could not start, so the offer is in your own browser.";
            }
            if (!Visible) { Bounds = Away; Show(); }
            var core = web!.CoreWebView2;
            core.Resume();
            var loaded = new TaskCompletionSource();
            void Loaded(object? _, CoreWebView2NavigationCompletedEventArgs e) => loaded.TrySetResult();
            core.NavigationCompleted += Loaded;
            core.Navigate(page);
            await Task.WhenAny(loaded.Task, Task.Delay(Patience));
            core.NavigationCompleted -= Loaded;

            answered = new();
            bool pressed = false;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Seen? seen = null;
            DateTime? listed = null;
            // With the offers there but no button on this one, there is nothing to wait for.
            for (var until = DateTime.UtcNow + Patience; !pressed && DateTime.UtcNow < until && !(DateTime.UtcNow - listed > Late); await Task.Delay(150))
            {
                if (IsDisposed || !Uri.TryCreate(core.Source, UriKind.Absolute, out var at) || at.Host != Host) break;
                seen = JsonSerializer.Deserialize<Seen>(await core.ExecuteScriptAsync(Press(offer)), Web) ?? seen;
                pressed = seen?.Pressed == true;
                if (seen?.Rows > 0) listed ??= DateTime.UtcNow;
            }
            (int Status, string Problem)? said = pressed && await Task.WhenAny(answered.Task, Task.Delay(Answer)) == answered.Task ? answered.Task.Result : null;
            if (IsDisposed) return null;
            bool agreed = said?.Status is >= 200 and < 300;
            Reason = agreed ? "" : said is { } no ? $"the site said no{(no.Problem != "" ? ": " + no.Problem : $" (error {no.Status})")}"
                : pressed ? "the site did not answer the button"
                : seen is null or { Rows: 0 } ? "no offers came up, so it is sold, or the site wants a pause or a login"
                : !seen.Found ? "this offer is not among the seller's any more"
                : "this offer has no \"Travel to Hideout\" button right now";
            Log($"travel {(agreed ? "ok" : Reason)}, {clock.ElapsedMilliseconds} ms, {seen?.Rows ?? 0} offers, buttons: {string.Join(" | ", seen?.Buttons ?? [])}");
            // Signed out, sold in the meantime, or the site has changed: the page says which.
            if (agreed) Rest();
            else
            {
                Present();
                Text = "Did not travel: " + Reason;
            }
            return null;
        }
        finally { (busy, answered) = (false, null); turn.Release(); }
    }

    /// Sends one request to the trade site from a page of the site itself, so that the browser puts the login with it. Only
    /// the answer and what the site says about its limits come back.
    public async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? body, CancellationToken stop)
    {
        await turn.WaitAsync(stop);
        int mine = ++asks;
        try
        {
            if (!await Start()) throw new TradeSiteException("The built-in browser could not start. It needs Microsoft Edge WebView2, which is part of Windows 11.");
            if (shown) throw new TradeSiteException("Close PoETool's trade site window first, then search again.");
            if (!Visible) { Bounds = Away; Show(); }
            var core = web!.CoreWebView2;
            core.Resume();
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var at) || at.Host != Host || at.AbsolutePath.StartsWith("/login"))
            {
                var loaded = new TaskCompletionSource();
                void Loaded(object? _, CoreWebView2NavigationCompletedEventArgs e) => loaded.TrySetResult();
                core.NavigationCompleted += Loaded;
                core.Navigate(TradePage);
                await Task.WhenAny(loaded.Task, Task.Delay(Patience, stop));
                core.NavigationCompleted -= Loaded;
                stop.ThrowIfCancellationRequested();
            }
            var asked = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                new JsonObject { ["expression"] = Fetch(method.Method, path, body), ["awaitPromise"] = true, ["returnByValue"] = true }.ToJsonString());
            if (await Task.WhenAny(asked, Task.Delay(Patience, stop)) != asked)
            {
                stop.ThrowIfCancellationRequested();
                throw new TradeSiteException("The trade site took too long to answer.");
            }
            if (JsonNode.Parse(await asked)?["result"]?["value"]?.GetValue<string>() is not { } said || JsonSerializer.Deserialize<Said>(said, Web) is not { } answer)
                throw new TradeSiteException("The trade site could not be reached.");
            var response = new HttpResponseMessage((System.Net.HttpStatusCode)answer.Status) { Content = new StringContent(answer.Text) };
            foreach (var (name, value) in answer.Headers) response.Headers.TryAddWithoutValidation(name, value);
            return response;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or JsonException)
        {
            throw new TradeSiteException("PoETool's browser window did not work. Try again.");
        }
        finally
        {
            turn.Release();
            RestLater(mine);
        }
    }

    /// Mostly more follows, so it stays awake for a while.
    private async void RestLater(int mine)
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        if (mine == asks && !busy && !shown && !IsDisposed && web is not null) Rest();
    }

    private static string Fetch(string method, string path, string? body) => $$"""
        (async () => {
            const answer = await fetch({{JsonSerializer.Serialize(path)}}, { method: {{JsonSerializer.Serialize(method)}}, credentials: 'same-origin',
                headers: {{(body is null ? "{}" : "{ 'Content-Type': 'application/json' }")}}, body: {{(body is null ? "undefined" : JsonSerializer.Serialize(body))}} });
            const headers = {};
            for (const [name, value] of answer.headers) if (name.startsWith('x-rate-limit') || name === 'retry-after') headers[name] = value;
            return JSON.stringify({ status: answer.status, headers, text: await answer.text() });
        })()
        """;

    private record Said(int Status, Dictionary<string, string> Headers, string Text);

    /// Presses the site's button on this one offer and on no other. Offers further down only get their
    /// buttons when they come into view.
    private static string Press(string offer) => $$"""
        (() => {
            const rows = [...document.querySelectorAll('[data-id]')];
            const row = rows.find(r => r.dataset.id === {{JsonSerializer.Serialize(offer)}});
            const buttons = row ? [...row.querySelectorAll('button')] : [];
            const button = buttons.find(b => /^travel to hideout$/i.test(b.textContent.trim()) && !b.disabled);
            const seen = { pressed: !!button, rows: rows.length, found: !!row, buttons: buttons.map(b => b.textContent.trim().slice(0, 40) + (b.disabled ? ' (off)' : '')).filter(t => t).slice(0, 8) };
            if (button) button.click();
            else if (row) row.scrollIntoView({ block: 'center' });
            else if (rows.length) window.scrollTo(0, document.body.scrollHeight);
            return seen;
        })()
        """;

    private record Seen(bool Pressed, int Rows, bool Found, string[] Buttons);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// Whether it worked and why not, to find out what went wrong; not which offer, nor anything about the player.
    private static void Log(string line)
    {
        try { File.AppendAllText(Path.Combine(Installation.Home, "trade-log.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void Present()
    {
        shown = true;
        if (StaysAway) return;
        var screen = Screen.PrimaryScreen!.WorkingArea;
        ShowInTaskbar = true;
        Size = new(Math.Min(1280, screen.Width), Math.Min(900, screen.Height));
        Location = new(screen.X + (screen.Width - Width) / 2, screen.Y + (screen.Height - Height) / 2);
        Show();
        Activate();
    }

    /// Out of sight, and asleep to leave the memory to the game.
    private async void Rest()
    {
        shown = signing = false;
        Hide();
        ShowInTaskbar = false;
        try { if (web is not null) await web.CoreWebView2.TrySuspendAsync(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    /// Deletes everything this browser has kept. True when nothing is left.
    public async Task<bool> SignOut()
    {
        if (starting is not null) await starting;
        web?.Dispose();
        Controls.Clear();
        (web, starting) = (null, null);
        shown = false;
        Hide();
        // Its processes need a moment to let go of the files.
        for (int i = 0; i < 40 && Directory.Exists(folder); i++)
        {
            try { Directory.Delete(folder, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(250); }
        }
        return !Directory.Exists(folder);
    }

    /// Closing the window only puts it away.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason != CloseReason.UserClosing) return;
        e.Cancel = true;
        Rest();
    }
}
