using System.Windows;
using Baremetal.Studio.ViewModels;

namespace Baremetal.Studio;

public partial class MainWindow : Window
{
    public MainWindow(WizardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
    }
}
