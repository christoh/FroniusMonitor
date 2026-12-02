namespace De.Hochstaetter.HomeAutomationClient.Extensions;

public static class ViewExtensions
{
    extension(StyledElement view)
    {
        /// <summary>
        /// Gives a view the view model the container holds for it and starts that view model's
        /// <see cref="ViewModelBase.Initialize"/> - what every page does in its constructor, so that an
        /// <c>Initialize</c> a view model gets later runs without anybody having to remember the view.
        /// </summary>
        /// <remarks>
        /// <para>
        /// From the constructor, after <c>InitializeComponent</c>. The view keeps its public parameterless constructor,
        /// which the XAML runtime loader and the previewer need (AVLN3001), and <c>TryGetRegistered</c> rather than
        /// <c>GetRegistered</c>, because the designer has no container: there the data context stays empty and the
        /// preview renders. See HomeAutomationClient.CodeBehindInjection.
        /// </para>
        /// <para>
        /// Not for a dialog body, which is handed its view model and has <c>DialogView</c> for this, and not for a page
        /// that starts its view model each time it is shown rather than once - <c>PowerFlowView</c>.
        /// </para>
        /// </remarks>
        /// <returns>The view model, or <see langword="null"/> in the designer.</returns>
        public T? UseViewModel<T>() where T : ViewModelBase
        {
            var viewModel = IoC.TryGetRegistered<T>();
            view.DataContext = viewModel;

            if (viewModel != null)
            {
                // Nobody can await it in a constructor; Initialize reports its own failures through
                // TaskExceptionHandler, and HandleTaskExceptions catches whatever escapes that all the same.
                ViewModelBase.HandleTaskExceptions(viewModel.Initialize);
            }

            return viewModel;
        }

        /// <summary>
        /// Gives a control the view model the container holds for it and does <b>not</b> start its
        /// <see cref="ViewModelBase.Initialize"/> - for a control that shows part of a singleton somebody else owns and
        /// starts. <c>AppMenuBar</c> and <c>DisplaySwitches</c> are the two: they show <see cref="MainViewModel"/> in
        /// <c>MainView</c> and in every desktop window that has the bars, and <c>MainView</c> is the one that starts it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="UseViewModel{T}"/> would be wrong here: <see cref="MainViewModel.Initialize"/> is the login, so a
        /// second start for every window that shows the menu bar would be a second login for every window.
        /// </para>
        /// <para>
        /// The data context is set on the control itself rather than inherited, because what it would inherit is not
        /// always the view model: in a <c>ChildWindow</c> it is the window. In the designer, which has no container,
        /// it is set to <see langword="null"/>, so the compiled bindings never see the wrong type either.
        /// </para>
        /// </remarks>
        /// <returns>The view model, or <see langword="null"/> in the designer.</returns>
        public T? ShareViewModel<T>() where T : ViewModelBase
        {
            var viewModel = IoC.TryGetRegistered<T>();
            view.DataContext = viewModel;
            return viewModel;
        }
    }

    extension(Window window)
    {
        /// <summary>
        /// Brings the window to the user, which is what asking for something that is already open has to do, and what
        /// a logout from a page window does for the main window, where the login now is. A minimized window is restored
        /// first: <see cref="Window.Activate"/> alone would make a window the user cannot see the active one, so the
        /// click would look as if it had done nothing at all.
        /// </summary>
        public void Reactivate()
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Activate();
        }
    }

    extension(Control view)
    {
        /// <summary>
        /// Calls <paramref name="onThemeChanged"/> whenever the application switches between light and dark, for as long
        /// as the view is loaded - for what the theme does not reach by itself, such as a converter that reads the
        /// theme's brushes once when it runs.
        /// </summary>
        /// <remarks>
        /// Subscribes on <c>Loaded</c> and unsubscribes on <c>Unloaded</c>, and that pairing is the point of this method:
        /// a page is kept and shown again, so a subscription made in the constructor, or one never removed, would add the
        /// handler once more on every navigation and run it N times per theme change for as long as the app runs.
        /// </remarks>
        public void FollowApplicationTheme(EventHandler onThemeChanged)
        {
            view.Loaded += (_, _) =>
            {
                if (Application.Current is { } application)
                {
                    application.ActualThemeVariantChanged += onThemeChanged;
                }
            };

            view.Unloaded += (_, _) =>
            {
                if (Application.Current is { } application)
                {
                    application.ActualThemeVariantChanged -= onThemeChanged;
                }
            };
        }
    }
}
