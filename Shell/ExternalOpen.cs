using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using KillerPDF.Services;

namespace KillerPDF
{
    /// <summary>
    /// Single-instance entry points: App forwards a second launch's file path here rather than
    /// starting another process.
    ///
    /// These stay on the window: RestoreAndActivate drives WindowState, Activate() and Topmost,
    /// which a UserControl does not have. The OpenInNewTab call routes through ActiveViewer so the
    /// forwarded file lands in whichever pane has focus.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>A forwarded path that arrived before the panes existed, replayed from Loaded.</summary>
        private string? _pendingExternalPath;

        private enum BrowserOpenFailure
        {
            TooLarge,
            NotPdf,
            DownloadFailed,
            TimedOut,
            FileError,
            Unusable,
        }

        private sealed class BrowserOpenException(BrowserOpenFailure failure) : System.Exception
        {
            internal BrowserOpenFailure Failure { get; } = failure;
        }

        public async void OpenFromExternal(string? path)
        {
            // A second launch is forwarded here off the pipe thread, and Application.MainWindow is
            // already set while this window's constructor is still running - so ActiveViewer can
            // still be null (it is assigned by InitSplitPanes). Hold the path and let Loaded
            // replay it rather than dereferencing null and losing the file the user double-clicked.
            if (ActiveViewer == null)
            {
                _pendingExternalPath = path;
                return;
            }

            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                ActiveViewer.OpenInNewTabExt(path!);
                return;
            }
            if (ProtocolRegistrar.TryGetTargetUrl(path, out var target, out var rejection) && target != null)
            {
                if (!ConfirmBrowserHost(target)) return;
                await OpenProtocolUrlAsync(target);
                return;
            }
            // #267 follow-up: say why a killerpdf: launch was refused. Without this the browser
            // hands off, the app comes up on an empty viewer and nothing explains it. NotAHandoff
            // stays silent because that is a plain path that simply is not on disk any more.
            if (rejection != ProtocolRegistrar.HandoffRejection.NotAHandoff)
                ShowRefusedHandoff(rejection);
        }

        /// <summary>The same dialog a failed browser download gets, with the refusal as the reason.</summary>
        private void ShowRefusedHandoff(ProtocolRegistrar.HandoffRejection rejection)
        {
            string reason = rejection switch
            {
                ProtocolRegistrar.HandoffRejection.UnknownCommand => Loc("Str_Handoff_UnknownCommand"),
                ProtocolRegistrar.HandoffRejection.MissingUrl => Loc("Str_Handoff_MissingUrl"),
                ProtocolRegistrar.HandoffRejection.MalformedUrl => Loc("Str_Handoff_MalformedUrl"),
                ProtocolRegistrar.HandoffRejection.SchemeNotAllowed => Loc("Str_Handoff_SchemeNotAllowed"),
                _ => Loc("Str_Handoff_Unusable"),
            };
            KillerDialog.Show(this,
                Loc("Str_Handoff_Failed") + "\n\n" + reason,
                "KillerPDF", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>Replay whatever arrived during startup. No-op in the normal case.</summary>
        internal void FlushPendingExternalOpen()
        {
            if (_pendingExternalPath == null) return;
            var path = _pendingExternalPath;
            _pendingExternalPath = null;
            OpenFromExternal(path);
        }

        // Any website can start a killerpdf:// open after one browser prompt, so KillerPDF names the host and
        // asks before it downloads anything, unless the user chose to always open PDFs from that host.
        private bool ConfirmBrowserHost(System.Uri target)
        {
            string? trusted = App.GetSetting(BrowserHostTrust.Setting);
            if (BrowserHostTrust.IsTrusted(trusted, target)) return true;
            RestoreAndActivate();
            var (result, always) = KillerDialog.ShowWithCheckbox(
                this,
                string.Format(Loc("Str_Handoff_ConfirmHost"), BrowserHostTrust.DisplayHost(target)),
                Loc("Str_Handoff_TrustHost"),
                "KillerPDF",
                MessageBoxButton.OKCancel);
            if (result != MessageBoxResult.OK) return false;
            if (always) App.SetSetting(BrowserHostTrust.Setting, BrowserHostTrust.Add(trusted, target));
            return true;
        }

        // The download runs off the window's thread, so a redirect's question comes back to it.
        private Task<bool> ConfirmBrowserRedirectAsync(System.Uri next)
            => Dispatcher.InvokeAsync(() => ConfirmBrowserHost(next)).Task;

        private async Task OpenProtocolUrlAsync(System.Uri target)
        {
            string temp = App.MakeTempFile("browser");
            try
            {
                // Redirects go through the gate, which asks again before the download moves to another host.
                var guard = PublicAddressGuard.CreateHandler();
                guard.AllowAutoRedirect = false;
                using var http = new HttpClient(new BrowserRedirects(guard, ConfirmBrowserRedirectAsync)) { Timeout = System.TimeSpan.FromSeconds(90) };
                using var response = await http.GetAsync(target, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                const long MaxBytes = 256L * 1024 * 1024;
                if (response.Content.Headers.ContentLength is long length && length > MaxBytes)
                    throw new BrowserOpenException(BrowserOpenFailure.TooLarge);

                using (var input = await response.Content.ReadAsStreamAsync())
                using (var output = File.Create(temp))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer)) > 0)
                    {
                        total += read;
                        if (total > MaxBytes)
                            throw new BrowserOpenException(BrowserOpenFailure.TooLarge);
                        await output.WriteAsync(buffer.AsMemory(0, read));
                    }
                }

                using (var check = File.OpenRead(temp))
                {
                    var magic = new byte[5];
                    if (check.Read(magic, 0, magic.Length) != magic.Length ||
                        System.Text.Encoding.ASCII.GetString(magic) != "%PDF-")
                        throw new BrowserOpenException(BrowserOpenFailure.NotPdf);
                }
                ActiveViewer.OpenInNewTabExt(temp);
            }
            catch (System.Exception ex)
            {
                try { File.Delete(temp); } catch { }
                if (ex is BrowserRedirectRefusedException) return;   // the user said no, as to the first host
                BrowserOpenFailure failure = ex switch
                {
                    BrowserOpenException known => known.Failure,
                    TaskCanceledException => BrowserOpenFailure.TimedOut,
                    HttpRequestException => BrowserOpenFailure.DownloadFailed,
                    IOException => BrowserOpenFailure.FileError,
                    _ => BrowserOpenFailure.Unusable,
                };
                ShowBrowserOpenFailure(failure);
            }
        }

        private void ShowBrowserOpenFailure(BrowserOpenFailure failure)
        {
            string reason = failure switch
            {
                BrowserOpenFailure.TooLarge => Loc("Str_Handoff_TooLarge"),
                BrowserOpenFailure.NotPdf => Loc("Str_Handoff_NotPdf"),
                BrowserOpenFailure.DownloadFailed => Loc("Str_Handoff_DownloadFailed"),
                BrowserOpenFailure.TimedOut => Loc("Str_Handoff_TimedOut"),
                BrowserOpenFailure.FileError => Loc("Str_Handoff_FileError"),
                _ => Loc("Str_Handoff_Unusable"),
            };
            KillerDialog.Show(this,
                Loc("Str_Handoff_Failed") + "\n\n" + reason,
                "KillerPDF", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        public void RestoreAndActivate()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero) SetForegroundWindow(handle);
            // Briefly toggle Topmost to pull the window in front without keeping it pinned.
            Topmost = true;
            Topmost = false;
            Focus();
        }

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetForegroundWindow(IntPtr hWnd);
    }
}
