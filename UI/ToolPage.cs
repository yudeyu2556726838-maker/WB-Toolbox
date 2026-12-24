using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WBToolbox.Native.Services;

namespace WBToolbox.Native.UI
{
    // Controls and per-page state are never shared between independent windows.
    internal abstract class ToolPage : IDisposable
    {
        internal FrameworkElement View { get; private set; }
        protected AppSettings settings { get; private set; }
        protected Action SaveSettingsQuietly { get; private set; }
        protected Window Owner { get; private set; }
        protected ResourceDictionary SkyResources { get; private set; }
        protected bool closed { get; private set; }
        protected string DefaultFooter { get; private set; }
        internal virtual string Footer { get { return DefaultFooter; } }
        internal event Action<string> StatusChanged;

        internal void Initialize(Window owner, AppSettings preferences, Action save,
            ResourceDictionary sky, string defaultFooter)
        {
            Owner = owner;
            settings = preferences;
            SaveSettingsQuietly = save;
            SkyResources = sky;
            DefaultFooter = defaultFooter;
            View = Build();
        }

        protected void Report(string message)
        {
            if (!closed && StatusChanged != null) StatusChanged(message);
        }

        protected abstract FrameworkElement Build();
        internal virtual void OnKey(KeyEventArgs args) { }
        internal virtual void OnThemeChanged() { }
        internal virtual void DismissPopups() { }
        internal virtual bool CanClose() { return true; }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            StatusChanged = null;
            Cleanup();
        }

        protected virtual void Cleanup() { }

        // Star rows share the space left after labels and controls have been measured.
        protected static RowDefinition AddRow(Grid grid, UIElement child, double weight = 0, double minimum = 0)
        {
            RowDefinition row = new RowDefinition
            {
                Height = weight > 0 ? new GridLength(weight, GridUnitType.Star) : GridLength.Auto,
                MinHeight = minimum
            };
            Grid.SetRow(child, grid.RowDefinitions.Count);
            grid.RowDefinitions.Add(row);
            grid.Children.Add(child);
            return row;
        }

        protected static ScrollViewer WrapScroll(UIElement content)
        {
            ScrollViewer scroll = new ScrollViewer();
            scroll.FocusVisualStyle = null;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.PanningMode = PanningMode.VerticalOnly;
            scroll.Content = content;
            return scroll;
        }
    }

    internal sealed class ImagePage : ToolPage
    {
        internal ImageEditor Editor { get; private set; }

        protected override FrameworkElement Build()
        {
            Editor = new ImageEditor(Owner);
            CardSurface card = UiFactory.Card(UiFactory.TranslatorBrush, 19, new Thickness(13, 11, 13, 12));
            card.Child = Editor;
            return WrapScroll(card);
        }

        internal override bool CanClose() { return Editor.TryClose(); }
        protected override void Cleanup() { Editor.Shutdown(); }
    }
}
