using System.Collections.Concurrent;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace FloatingLyrics;

internal sealed class NeteaseBrowserLogin
{
    private const string Home = "https://music.163.com/";
    private const uint Resize = 0x0005;
    private const uint Move = 0x0003;
    private const uint Close = 0x0010;
    private const uint Destroy = 0x0002;
    private const uint Dispatch = 0x8001;
    private static readonly SemaphoreSlim WindowSlot = new(1);
    private static bool loaderConfigured;

    private readonly string loaderDirectory;
    private readonly string profileDirectory;

    public NeteaseBrowserLogin(string loaderDirectory, string profileDirectory)
    {
        this.loaderDirectory = loaderDirectory;
        this.profileDirectory = profileDirectory;
    }

    public async Task<NeteaseLogin> OpenAsync(string title, Func<string, CancellationToken, Task<NeteaseLogin?>> verify,
        CancellationToken token)
    {
        await WindowSlot.WaitAsync(token).ConfigureAwait(false);
        try
        {
            IntPtr owner = GetForegroundWindow();
            GetWindowThreadProcessId(owner, out uint processId);
            if (processId != Environment.ProcessId)
                owner = IntPtr.Zero;

            var window = new SignInWindow(title, owner, loaderDirectory, profileDirectory, verify, token);
            var thread = new Thread(window.Run) { Name = "LHM music web sign-in", IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return await window.Completion.ConfigureAwait(false);
        }
        finally
        {
            WindowSlot.Release();
        }
    }

    private sealed class SignInWindow
    {
        private readonly string title;
        private readonly IntPtr owner;
        private readonly string loaderDirectory;
        private readonly string profileDirectory;
        private readonly Func<string, CancellationToken, Task<NeteaseLogin?>> verify;
        private readonly CancellationToken caller;
        private readonly TaskCompletionSource<NeteaseLogin> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> posted = new();
        private CoreWebView2Controller? controller;
        private CancellationTokenSource? lifetime;
        private IntPtr handle;
        private NeteaseLogin? login;
        private Exception? failure;

        public SignInWindow(string title, IntPtr owner, string loaderDirectory, string profileDirectory,
            Func<string, CancellationToken, Task<NeteaseLogin?>> verify, CancellationToken caller)
        {
            this.title = title;
            this.owner = owner;
            this.loaderDirectory = loaderDirectory;
            this.profileDirectory = profileDirectory;
            this.verify = verify;
            this.caller = caller;
        }

        public Task<NeteaseLogin> Completion => completion.Task;

        public void Run()
        {
            string className = "LhmNeteaseSignIn" + Guid.NewGuid().ToString("N");
            IntPtr instance = GetModuleHandle(null);
            WindowProcedure procedure = OnMessage;
            var options = new WindowClass
            {
                Procedure = Marshal.GetFunctionPointerForDelegate(procedure),
                Instance = instance,
                Cursor = LoadCursor(IntPtr.Zero, new IntPtr(32512)),
                Background = new IntPtr(6),
                Name = className
            };
            bool registered = false;
            try
            {
                caller.ThrowIfCancellationRequested();
                registered = RegisterClass(ref options) != 0;
                if (!registered)
                    throw new Win32Exception();

                int width = Math.Min(1040, Math.Max(400, GetSystemMetrics(0) - 72));
                int height = Math.Min(810, Math.Max(360, GetSystemMetrics(1) - 100));
                handle = CreateWindowEx(0, className, title, 0x00CF0000,
                    (GetSystemMetrics(0) - width) / 2, (GetSystemMetrics(1) - height) / 2,
                    width, height, owner, IntPtr.Zero, instance, IntPtr.Zero);
                if (handle == IntPtr.Zero)
                    throw new Win32Exception();

                using var operation = new CancellationTokenSource(TimeSpan.FromMinutes(8));
                lifetime = operation;
                using CancellationTokenRegistration cancel = caller.Register(() => PostMessage(handle, Close, IntPtr.Zero, IntPtr.Zero));
                SynchronizationContext.SetSynchronizationContext(new WindowContext(handle, posted));
                _ = SignInAsync(operation.Token);
                while (GetMessage(out WindowMessage message, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref message);
                    DispatchMessage(ref message);
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                if (handle != IntPtr.Zero)
                    DestroyWindow(handle);
                if (registered)
                    UnregisterClass(className, instance);
                GC.KeepAlive(procedure);
            }

            if (caller.IsCancellationRequested)
                completion.TrySetCanceled(caller);
            else if (failure is not null)
                completion.TrySetException(failure);
            else if (login is not null)
                completion.TrySetResult(login);
            else
                completion.TrySetException(new NeteaseException("account.web-cancelled"));
        }

        private async Task SignInAsync(CancellationToken token)
        {
            try
            {
                if (!loaderConfigured)
                {
                    CoreWebView2Environment.SetLoaderDllFolderPath(loaderDirectory);
                    loaderConfigured = true;
                }

                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profileDirectory);
                token.ThrowIfCancellationRequested();
                CoreWebView2ControllerOptions options = environment.CreateCoreWebView2ControllerOptions();
                options.IsInPrivateModeEnabled = true;
                controller = await environment.CreateCoreWebView2ControllerAsync(handle, options);
                token.ThrowIfCancellationRequested();
                FitWindow(handle);

                CoreWebView2 view = controller.CoreWebView2;
                Configure(view);
                view.Navigate(Home);
                controller.IsVisible = true;
                ShowWindow(handle, 1);
                SetForegroundWindow(handle);
                controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
                login = await WaitForLoginAsync(view, token);
            }
            catch (OperationCanceledException) { }
            catch (WebView2RuntimeNotFoundException)
            {
                failure = new NeteaseException("account.web-runtime");
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                try { controller?.Close(); }
                catch (COMException) { }
                finally
                {
                    controller = null;
                    DestroyWindow(handle);
                    handle = IntPtr.Zero;
                }
            }
        }

        private void Configure(CoreWebView2 view)
        {
            view.Settings.AreDevToolsEnabled = false;
            view.Settings.AreDefaultContextMenusEnabled = false;
            view.Settings.AreHostObjectsAllowed = false;
            view.Settings.IsWebMessageEnabled = false;
            view.Settings.IsPasswordAutosaveEnabled = false;
            view.Settings.IsGeneralAutofillEnabled = false;
            view.NavigationStarting += (_, args) => args.Cancel = !IsNetEasePage(args.Uri);
            view.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (IsNetEasePage(args.Uri))
                    view.Navigate(args.Uri);
            };
            view.DownloadStarting += (_, args) => args.Cancel = true;
            view.ProcessFailed += (_, args) =>
            {
                if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
                {
                    failure = new NeteaseException("account.web-failed");
                    lifetime?.Cancel();
                }
            };
        }

        private async Task<NeteaseLogin> WaitForLoginAsync(CoreWebView2 view, CancellationToken token)
        {
            string? lastSession = null;
            long nextCheckAt = 0;
            while (true)
            {
                await Task.Delay(1_400, token);
                if (!Uri.TryCreate(view.Source, UriKind.Absolute, out Uri? source) || source.IdnHost != "music.163.com")
                    continue;

                List<CoreWebView2Cookie> cookies = await view.CookieManager.GetCookiesAsync(Home);
                token.ThrowIfCancellationRequested();
                string? session = NeteaseAccount.SelectCookie(cookies.Where(cookie => cookie.Name is "MUSIC_U" or "__csrf")
                    .Select(cookie => $"{cookie.Name}={cookie.Value}"));
                if (session is null || (session == lastSession && Environment.TickCount64 < nextCheckAt))
                    continue;

                lastSession = session;
                nextCheckAt = Environment.TickCount64 + 8_000;
                NeteaseLogin? verified = await verify(session, token);
                if (verified is not null)
                    return verified;
            }
        }

        private IntPtr OnMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case Close:
                    ShowWindow(window, 0);
                    lifetime?.Cancel();
                    return IntPtr.Zero;
                case Destroy:
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                case Resize:
                case Move:
                    try { FitWindow(window); }
                    catch (COMException) { }
                    break;
                case Dispatch:
                    while (posted.TryDequeue(out var work))
                        work.Callback(work.State);
                    return IntPtr.Zero;
            }
            return DefWindowProc(window, message, wParam, lParam);
        }

        private void FitWindow(IntPtr window)
        {
            if (controller is not null && GetClientRect(window, out WindowRect client))
            {
                controller.Bounds = Rectangle.FromLTRB(client.Left, client.Top, client.Right, client.Bottom);
                controller.NotifyParentWindowPositionChanged();
            }
        }
    }

    private static bool IsNetEasePage(string address) => Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.IdnHost == "music.163.com" || uri.IdnHost.EndsWith(".music.163.com", StringComparison.Ordinal) ||
         uri.IdnHost is "reg.163.com" or "id.163.com" or "passport.163.com" or "qa-yyy.igame.163.com");

    private sealed class WindowContext : SynchronizationContext
    {
        private readonly IntPtr window;
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> queue;

        public WindowContext(IntPtr window, ConcurrentQueue<(SendOrPostCallback, object?)> queue)
        {
            this.window = window;
            this.queue = queue;
        }

        public override void Post(SendOrPostCallback callback, object? state)
        {
            queue.Enqueue((callback, state));
            PostMessage(window, Dispatch, IntPtr.Zero, IntPtr.Zero);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public IntPtr Procedure;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? Menu;
        public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowMessage
    {
        public IntPtr Window;
        public uint Message;
        public IntPtr WParam, LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClass(ref WindowClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string name, IntPtr instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string windowClass, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out WindowRect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMessage(out WindowMessage message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref WindowMessage message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessage(ref WindowMessage message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int code);
}
