using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.Identity.Presentation
{
    public partial class AccountView : UserControl
    {
        private bool syncing;

        public AccountView()
        {
            InitializeComponent();
            DataContextChanged += (_, e) =>
            {
                if (e.OldValue is AccountViewModel old)
                {
                    old.ClearPasswords -= Clear;
                    old.PropertyChanged -= OnViewModelPropertyChanged;
                }
                if (e.NewValue is AccountViewModel next)
                {
                    next.ClearPasswords += Clear;
                    next.PropertyChanged += OnViewModelPropertyChanged;
                }
                Clear();
            };
            Unloaded += (_, __) => Clear();
        }

        private void Clear()
        {
            syncing = true;
            try
            {
                PasswordInput.Clear();
                ConfirmationInput.Clear();
                UpdatePasswordHints();
            }
            finally
            {
                syncing = false;
            }
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (syncing || !(sender is AccountViewModel vm)) return;
            if (e.PropertyName == nameof(AccountViewModel.Password) ||
                e.PropertyName == nameof(AccountViewModel.Confirmation) ||
                e.PropertyName == nameof(AccountViewModel.HidePassword))
            {
                syncing = true;
                try
                {
                    if (PasswordInput.Password != vm.Password)
                        PasswordInput.Password = vm.Password ?? "";
                    if (ConfirmationInput.Password != vm.Confirmation)
                        ConfirmationInput.Password = vm.Confirmation ?? "";
                    UpdatePasswordHints();
                }
                finally
                {
                    syncing = false;
                }
            }
        }

        private void UpdatePasswordHints()
        {
            var hide = !(DataContext is AccountViewModel vm) || vm.HidePassword;
            if (PasswordHint != null)
                PasswordHint.Visibility = hide && PasswordInput.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (ConfirmationHint != null)
                ConfirmationHint.Visibility = hide && ConfirmationInput.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (!syncing && DataContext is AccountViewModel vm) vm.Password = PasswordInput.Password;
            UpdatePasswordHints();
        }

        private void ConfirmationChanged(object sender, RoutedEventArgs e)
        {
            if (!syncing && DataContext is AccountViewModel vm) vm.Confirmation = ConfirmationInput.Password;
            UpdatePasswordHints();
        }
    }
}
