using System;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace HydrViewerUWP
{
    /// <summary>
    /// Application entry point. Provides singleton behavior for the UWP app and
    /// launches the main viewer page, forwarding any launch arguments (e.g. a PDF
    /// path or URL) so the viewer can open a document immediately.
    /// </summary>
    sealed partial class App : Application
    {
        public App()
        {
            // Subscribe BEFORE InitializeComponent so even a failure while parsing
            // App.xaml is captured in crash.log instead of killing the process silently.
            this.UnhandledException += OnUnhandledException;
            // Crashes on background threads never reach Application.UnhandledException;
            // the process still dies, but the log line survives (AppendAllText is
            // synchronous and closes the file on every write).
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;

            AppendLog("=== HydrViewerUWP starting === " + GetIdentityInfo());
            this.InitializeComponent();
            AppendLog("App ctor: InitializeComponent done");
            this.Suspending += OnSuspending;
        }

        /// <summary>
        /// Invoked when the application is launched normally by the end user.
        /// </summary>
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            AppendLog("OnLaunched: entered (prelaunch=" + e.PrelaunchActivated + ", args='" + e.Arguments + "')");

            Frame rootFrame = Window.Current.Content as Frame;

            // Do not repeat app initialization when the Window already has content,
            // just ensure that the window is active.
            if (rootFrame == null)
            {
                // Create a Frame to act as the navigation context and navigate to the first page.
                rootFrame = new Frame();
                rootFrame.NavigationFailed += OnNavigationFailed;
                Window.Current.Content = rootFrame;
            }

            if (e.PrelaunchActivated == false)
            {
                if (rootFrame.Content == null)
                {
                    // Pass the launch arguments (file path / URI) to the main page.
                    rootFrame.Navigate(typeof(MainPage), e.Arguments);
                    AppendLog("MainPage navigated");
                }

                // Ensure the current window is active.
                Window.Current.Activate();
                AppendLog("OnLaunched: window activated");
            }
        }

        /// <summary>
        /// Invoked when Navigation to a certain page fails.
        /// </summary>
        void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        /// <summary>
        /// Invoked when the application is being suspended.
        /// </summary>
        private void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            // TODO: Save application state and stop any background activity.
            deferral.Complete();
        }

        /// <summary>
        /// Records otherwise-unhandled exceptions to crash.log and keeps the process
        /// alive so the window does not disappear abruptly. Diagnostics only: the
        /// handler itself must never be the reason an app fails.
        /// </summary>
        private void OnUnhandledException(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            AppendLog("UNHANDLED EXCEPTION: " + (e.Exception != null ? e.Exception.ToString() : e.Message));
            e.Handled = true;
        }

        /// <summary>
        /// Last-resort logger for exceptions on non-UI threads. NOTE: the parameter
        /// type is System.UnhandledExceptionEventArgs, fully qualified because
        /// Windows.UI.Xaml defines one too (CS0104 otherwise).
        /// </summary>
        private static void OnAppDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
        {
            AppendLog("AppDomain UNHANDLED EXCEPTION (background thread): " +
                      (e.ExceptionObject != null ? e.ExceptionObject.ToString() : "unknown"));
        }

        /// <summary>
        /// Identifies exactly which build and OS produced a log line, so a stale
        /// registration (an old build without logging, or a different package
        /// family) can be spotted at a glance.
        /// </summary>
        private static string GetIdentityInfo()
        {
            try
            {
                Package package = Package.Current;
                return string.Format("package={0}; OS={1}", package.Id.FullName, Environment.OSVersion);
            }
            catch
            {
                return "identity=unavailable; OS=" + Environment.OSVersion;
            }
        }

        /// <summary>
        /// Best-effort diagnostic log written to the app's LocalState folder, i.e.
        /// %LOCALAPPDATA%\Packages\RJMultiDev.HydrViewerUWP_*\LocalState\HydrViewerUWP\crash.log.
        /// If the app crashes on launch, this is the first file to inspect: it shows
        /// how far startup got and the full exception text of anything unhandled.
        /// </summary>
        private static void AppendLog(string message)
        {
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "HydrViewerUWP");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(dir, "crash.log"),
                    string.Format("[{0:O}] {1}{2}", DateTime.Now, message, Environment.NewLine));
            }
            catch
            {
                // Logging must never be the reason an app fails.
            }
        }
    }
}