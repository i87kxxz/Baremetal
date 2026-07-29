using System.Windows;
using System.Windows.Controls;
using Baremetal.Studio.ViewModels.Pages;

namespace Baremetal.Studio.Views;

public partial class LocaleAccountStepView : UserControl
{
    public LocaleAccountStepView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Unloaded += (_, _) =>
        {
            if (DataContext is LocaleAccountPageViewModel vm)
            {
                vm.ClearSecurePassword();
            }
        };
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is LocaleAccountPageViewModel oldVm)
        {
            oldVm.ClearSecurePassword();
        }
    }

    private void LocalPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is not LocaleAccountPageViewModel vm || sender is not PasswordBox box)
        {
            return;
        }

        vm.SetSecurePassword(box.SecurePassword.Length == 0 ? null : box.SecurePassword.Copy());
    }
}
