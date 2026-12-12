using System.Windows;
using System.Windows.Media.Animation;

namespace NexusOptimizer;

public partial class MainWindow : Window
{
    readonly MainViewModel model = new();
    public MainWindow()
    {
        InitializeComponent();
        DataContext = model;
        Loaded += (_, _) => model.Refresh.Execute(null);
        Closing += (_, e) => e.Cancel = model.Busy;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(model.Selected)) return;
            Scroller.ScrollToTop();
            if (SystemParameters.ClientAreaAnimation)
                Scroller.BeginAnimation(OpacityProperty, new DoubleAnimation(.35, 1, TimeSpan.FromMilliseconds(180)));
        };
    }
}
