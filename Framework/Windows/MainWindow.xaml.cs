using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace NoteTask
{
    /// <summary>
    /// An empty window that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            var presenter = this.AppWindow.Presenter as OverlappedPresenter;
            if (presenter != null)
            {
                var hWindow = WindowNative.GetWindowHandle(this);
                var windowID = Win32Interop.GetWindowIdFromWindow(hWindow);
                var displayArea = DisplayArea.GetFromWindowId(windowID, DisplayAreaFallback.Nearest);

                var maxWidth = 1920;
                var maxHeight = 1080;
                
                if (displayArea != null)
                {
                    maxWidth = displayArea.OuterBounds.Width;
                    maxHeight = displayArea.OuterBounds.Height;
                }

                presenter.PreferredMinimumWidth = 640;
                presenter.PreferredMinimumHeight = 360;
                presenter.PreferredMaximumWidth = maxWidth;
                presenter.PreferredMaximumHeight = maxHeight;
                presenter.Maximize();
            }

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
        }
    }
}
