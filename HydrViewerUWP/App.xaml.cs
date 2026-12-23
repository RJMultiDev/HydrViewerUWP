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
            this.InitializeComponent();
            this.Suspending += OnSuspending;
            this.UnhandledException += OnUnhandledException;
            AppendLog("App constructor started");
        }

        /// <summary>
        /// Invoked when the application is launched normally by the end user.
        /// </summary>
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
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