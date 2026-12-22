using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Trazal.Identity.Application;
using Trazal.Identity.Domain;

namespace Trazal.Desktop.Modules.Identity.Presentation
{
    public sealed class AccountViewModel : Observable
    {
        private readonly AccountSession session;
        private readonly IGoogleAuthorization google;
        private CancellationTokenSource googleCancellation;
        public bool GoogleConfigured => Configured && google != null;
        public string GoogleHint => GoogleConfigured ? "Se abrirá tu navegador para elegir tu cuenta." : "Google estará disponible al configurar el cliente de escritorio.";
        public bool WaitingForGoogle => googleCancellation != null;
        private readonly Action changed;
        private readonly Action<bool> setWorkspaceBusy;
        private string mode = "login", email = "", password = "", confirmation = "", message = "";
        private bool working, remember, showPassword, isErrorMessage;
        public event Action ClearPasswords;
        public bool Configured { get; }
        public bool PendingConfiguration => !Configured;
        public string ConfigurationMessage { get; }
        public string AccountEmail => session?.Current?.Email ?? "";
        public bool SignedIn => session?.Current != null;
        public bool SignedOut => !SignedIn;
        public bool PasswordAvailable => SignedIn && session.NeedsOnlineCheck == false && session.Current.HasPasswordProvider;
        public string PasswordHint => session?.NeedsOnlineCheck == true ? "Comprueba tu sesión para consultar las opciones de seguridad."
            : PasswordAvailable ? "Recibe un enlace en tu correo para elegir una nueva contraseña en el navegador."
            : session?.Current?.HasGoogleProvider == true ? "Accedes con Google. Tu contraseña se administra en tu cuenta de Google."
            : "Esta cuenta no tiene una contraseña de Trazal. Utiliza tu proveedor de acceso.";
        public bool IsLoginMode => mode == "login";
        public bool IsRegistration => mode == "register";
        public bool IsResetMode => mode == "reset";
        public bool HasPassword => mode != "reset";
        public bool ShowPassword
        {
            get => showPassword;
            set
            {
                if (Set(ref showPassword, value))
                {
                    Notify(nameof(HidePassword));
                    Notify(nameof(PasswordToggleLabel));
                }
            }
        }
        public bool HidePassword => !ShowPassword;
        public string PasswordToggleLabel => ShowPassword ? "Ocultar" : "Mostrar";
        public bool IsWorking => working;
        public bool CanEdit => !working;
        public bool Remember { get => remember; set => Set(ref remember, value); }
        public string Email
        {
            get => email;
            set
            {
                if (Set(ref email, value ?? ""))
                    NotifyValidation();
            }
        }
        public string Password
        {
            get => password;
            set
            {
                if (Set(ref password, value ?? ""))
                    NotifyValidation();
            }
        }
        public string Confirmation
        {
            get => confirmation;
            set
            {
                if (Set(ref confirmation, value ?? ""))
                    NotifyValidation();
            }
        }
        public string ValidationMessage
        {
            get
            {
                if (!Configured || working || SignedIn) return "";
                if (string.IsNullOrWhiteSpace(email))
                    return "Escribe tu correo electrónico para continuar.";
                if (!Credentials.IsEmail(email))
                    return "Escribe un correo electrónico válido (ej. nombre@empresa.com).";
                if (!HasPassword) return "";
                if (string.IsNullOrEmpty(password))
                    return "Escribe tu contraseña para continuar.";
                if (password.Length > 4096)
                    return "La contraseña excede la longitud máxima permitida.";
                if (IsRegistration)
                {
                    if (password.Length < 8)
                        return "La contraseña debe tener al menos 8 caracteres (llevas " + password.Length + ").";
                    if (string.IsNullOrEmpty(confirmation))
                        return "Confirma tu contraseña para habilitar «Crear cuenta».";
                    if (password != confirmation)
                        return "Las contraseñas no coinciden.";
                }
                return "";
            }
        }
        public bool HasValidationMessage => !string.IsNullOrEmpty(ValidationMessage);
        /// <summary>Un campo todavía vacío es algo por hacer, no un error.</summary>
        public bool MessageIsHint => string.IsNullOrWhiteSpace(email) || (HasPassword && Credentials.IsEmail(email) && (string.IsNullOrEmpty(password) || (IsRegistration && password.Length >= 8 && string.IsNullOrEmpty(confirmation))));
        public bool IsVerified => session?.Current?.EmailVerified == true;
        public bool NeedsVerification => !IsVerified;
        public string Message
        {
            get => message;
            private set
            {
                if (Set(ref message, value ?? ""))
                    Notify(nameof(HasMessage));
            }
        }
        public bool HasMessage => !string.IsNullOrEmpty(Message);
        public bool IsErrorMessage { get => isErrorMessage; private set => Set(ref isErrorMessage, value); }
        public string Title => SignedIn ? "Mi cuenta" : IsRegistration ? "Crear una cuenta" : mode == "reset" ? "Recuperar acceso" : "Iniciar sesión";
        public string SubmitLabel => working ? "Un momento…" : IsRegistration ? "Crear cuenta" : mode == "reset" ? "Enviar enlace" : "Iniciar sesión";
        public string SessionStatus => session?.NeedsOnlineCheck == true ? "Sesión pendiente de comprobar en línea"
            : session?.Current?.EmailVerified == true ? "Correo confirmado" : "Confirma tu correo para habilitar la sincronización";
        public ICommand LoginMode { get; }
        public ICommand RegisterMode { get; }
        public ICommand ResetMode { get; }
        public ICommand TogglePasswordVisibility { get; }
        public ICommand Submit { get; }
        public ICommand SignOut { get; }
        public ICommand Verify { get; }
        public ICommand ChangePassword { get; }
        public ICommand RefreshIdentity { get; }
        public ICommand Back { get; }
        public ICommand GoogleSignIn { get; }
        public ICommand CancelGoogle { get; }

        public AccountViewModel(AccountSession session, bool configured, string configurationMessage, Action changed, Action back, Action<bool> setWorkspaceBusy = null, IGoogleAuthorization google = null)
        {
            this.google = google;
            this.session = session; this.changed = changed; this.setWorkspaceBusy = setWorkspaceBusy; Configured = configured; ConfigurationMessage = configurationMessage;
            LoginMode = new ActionCommand(_ => Switch("login"), _ => !working);
            RegisterMode = new ActionCommand(_ => Switch("register"), _ => !working);
            ResetMode = new ActionCommand(_ => Switch("reset"), _ => !working);
            TogglePasswordVisibility = new ActionCommand(_ => ShowPassword = !ShowPassword, _ => !working);
            Submit = new ActionCommand(async _ => await Run(SubmitAsync), _ => CanSubmit());
            SignOut = new ActionCommand(async _ => await Run(async () => { await session.SignOutAsync(CancellationToken.None); ClearSecretFields(); changed(); }), _ => SignedIn && !working);
            Verify = new ActionCommand(async _ => await Run(async () => { await session.SendVerificationAsync(CancellationToken.None); IsErrorMessage = false; Message = "Enlace enviado. Revisa tu correo y la carpeta de spam."; }), _ => SignedIn && !working);
            ChangePassword = new ActionCommand(async _ => await Run(async () =>
            {
                await session.SendPasswordChangeLinkAsync(CancellationToken.None);
                IsErrorMessage = false;
                Message = "Solicitud enviada. Revisa tu correo y spam; completa el cambio desde el enlace. Después vuelve a iniciar sesión si se solicita. Tus obras locales se conservan.";
            }), _ => Configured && PasswordAvailable && !working);
            RefreshIdentity = new ActionCommand(async _ => await Run(async () =>
            {
                await session.CheckIdentityAsync(CancellationToken.None);
                changed();
            }), _ => SignedIn && !working);
            Back = new ActionCommand(_ => back(), _ => !working);
            GoogleSignIn = new ActionCommand(async _ => await Run(async () =>
            {
                using (googleCancellation = new CancellationTokenSource())
                {
                    Notify(nameof(WaitingForGoogle)); RefreshCommands();
                    IsErrorMessage = false;
                    Message = "Completa el acceso en tu navegador. Después volverás a tu espacio en Trazal.";
                    try { await session.AuthenticateGoogleAsync(google, remember, googleCancellation.Token); ClearSecretFields(); changed(); }
                    finally { googleCancellation = null; Notify(nameof(WaitingForGoogle)); }
                }
            }), _ => GoogleConfigured && SignedOut && !working);
            CancelGoogle = new ActionCommand(_ => googleCancellation?.Cancel(), _ => WaitingForGoogle);
        }

        private bool CanSubmit() => Configured && !working && SignedOut && Credentials.IsEmail(email)
            && (!HasPassword || (!string.IsNullOrEmpty(password) && password.Length <= 4096))
            && (!IsRegistration || (password.Length >= 8 && password == confirmation));

        private void Switch(string next)
        {
            mode = next; IsErrorMessage = false; Message = ""; ClearSecretFields();
            Notify(nameof(IsLoginMode)); Notify(nameof(IsRegistration)); Notify(nameof(IsResetMode));
            Notify(nameof(HasPassword)); Notify(nameof(Title)); Notify(nameof(SubmitLabel));
            NotifyValidation();
        }
        private async Task SubmitAsync()
        {
            if (!HasPassword)
            {
                await session.ResetPasswordAsync(email, CancellationToken.None);
                IsErrorMessage = false;
                Message = "Si el correo tiene una cuenta, recibirás un enlace para restablecer la contraseña.";
                return;
            }
            await session.AuthenticateAsync(email, password, IsRegistration, remember, CancellationToken.None);
            ClearSecretFields();
            changed();
        }
        private async Task Run(Func<Task> action)
        {
            if (working) return;
            working = true; IsErrorMessage = false; Message = ""; UpdateWorking();
            try { await action(); }
            catch (OperationCanceledException) { IsErrorMessage = true; Message = "Acceso con Google cancelado. Puedes intentarlo de nuevo."; }
            catch (IdentityException ex) { IsErrorMessage = true; Message = ex.Message; }
            catch (ArgumentException ex) { IsErrorMessage = true; Message = ex.Message; }
            catch (Exception) { IsErrorMessage = true; Message = "No se pudo completar la operación. Tus obras siguen guardadas en este equipo."; }
            finally { working = false; UpdateWorking(); Notify(nameof(SessionStatus)); Notify(nameof(IsVerified)); Notify(nameof(NeedsVerification)); Notify(nameof(PasswordAvailable)); Notify(nameof(PasswordHint)); NotifyValidation(); }
        }
        private void ClearSecretFields()
        {
            ShowPassword = false;
            password = "";
            confirmation = "";
            Notify(nameof(Password));
            Notify(nameof(Confirmation));
            ClearPasswords?.Invoke();
            NotifyValidation();
        }
        private void NotifyValidation()
        {
            Notify(nameof(ValidationMessage));
            Notify(nameof(HasValidationMessage));
            Notify(nameof(MessageIsHint));
            RefreshCommands();
        }
        private void UpdateWorking() { setWorkspaceBusy?.Invoke(working); Notify(nameof(IsWorking)); Notify(nameof(CanEdit)); Notify(nameof(SubmitLabel)); NotifyValidation(); }
        private static void RefreshCommands() => CommandManager.InvalidateRequerySuggested();
    }
}
