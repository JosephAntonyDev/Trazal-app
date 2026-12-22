using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Trazal.Identity.Application;
using Trazal.Identity.Domain;
using Trazal.Identity.Adapters.Firebase;
using Trazal.Identity.Adapters.Files;
using Trazal.Identity.Adapters.Windows;
using Trazal.Identity.Adapters.Google;
using Trazal.Desktop.Modules.Identity.Presentation;

namespace Trazal.Tests
{
    internal static partial class Program
    {
        private sealed class IdentityClock : IClock { public DateTime Now = new DateTime(2026, 11, 14, 0, 0, 0, DateTimeKind.Utc); public DateTime UtcNow => Now; }
        private sealed class MemorySession : ISessionStore
        {
            public RememberedSession Saved;
            public RememberedSession Read() => Saved;
            public void Save(RememberedSession value) { Saved = value; }
            public void Clear() { Saved = null; }
        }
        private sealed class FakeIdentity : IIdentityProvider, IGoogleIdentityProvider
        {
            public string Uid = "account-one";
            public bool Verified = true, PasswordProvider = true, RejectRefresh;
            public int RefreshCalls, LoginCalls, ResetCalls;
            public string ResetEmail;
            public readonly IdentityClock Clock = new IdentityClock();
            private IdentityTokens Tokens() => new IdentityTokens
            {
                Identity = new AccountIdentity { Uid = Uid, Email = "test@example.com", EmailVerified = Verified, HasPasswordProvider = PasswordProvider },
                IdToken = "id-token", RefreshToken = "refresh-token", ExpiresAtUtc = Clock.UtcNow.AddHours(1)
            };
            public Task<IdentityTokens> SignInAsync(string email, string password, CancellationToken cancellation) { LoginCalls++; return Task.FromResult(Tokens()); }
            public Task<IdentityTokens> RegisterAsync(string email, string password, CancellationToken cancellation) => SignInAsync(email, password, cancellation);
            public Task<IdentityTokens> SignInGoogleAsync(string token, CancellationToken cancellation) { Equal("google-token", token); return Task.FromResult(Tokens()); }
            public async Task<IdentityTokens> RefreshAsync(string token, CancellationToken cancellation)
            {
                RefreshCalls++; await Task.Delay(5, cancellation);
                if (RejectRefresh) throw new IdentityException("session_expired", "Vuelve a iniciar sesión.");
                return Tokens();
            }
            public Task<AccountIdentity> GetIdentityAsync(string token, CancellationToken cancellation) => Task.FromResult(Tokens().Identity);
            public Task SendVerificationAsync(string token, CancellationToken cancellation) => Task.CompletedTask;
            public Task SendPasswordResetAsync(string email, CancellationToken cancellation) { ResetCalls++; ResetEmail = email; return Task.CompletedTask; }
        }
        private static void Login(AccountSession session, bool remember = false) => session.AuthenticateAsync("test@example.com", "test-password", false, remember, CancellationToken.None).GetAwaiter().GetResult();
        private static void IdentityReject(string code, Func<Task> action)
        {
            try { action().GetAwaiter().GetResult(); }
            catch (IdentityException ex) { Equal(code, ex.Code); return; }
            throw new Exception("Se esperaba rechazo de identidad: " + code);
        }
        private sealed class FirebaseHttp : HttpMessageHandler
        {
            public readonly Queue<string> Replies = new Queue<string>();
            public readonly List<string> Paths = new List<string>();
            public readonly List<string> Bodies = new List<string>();
            public HttpStatusCode Status = HttpStatusCode.OK;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Paths.Add(request.RequestUri.AbsoluteUri);
                Bodies.Add(await request.Content.ReadAsStringAsync());
                Equal("https", request.RequestUri.Scheme);
                return new HttpResponseMessage(Status) { Content = new StringContent(Replies.Dequeue(), Encoding.UTF8, "application/json") };
            }
        }
        private static void IdentityTests(string root)
        {
            GoogleIdentityTests();
            Check("Cambio por correo usa identidad comprobada y conserva la sesión local", () =>
            {
                var provider = new FakeIdentity(); var storage = new MemorySession(); var session = new AccountSession(provider, storage, provider.Clock);
                Login(session, true);
                session.SendPasswordChangeLinkAsync(CancellationToken.None).GetAwaiter().GetResult();
                Equal(1, provider.RefreshCalls); Equal(1, provider.ResetCalls); Equal("test@example.com", provider.ResetEmail);
                Equal("account-one", session.Current.Uid); Equal("account-one", storage.Saved.Uid);
            });
            Check("Cambio por correo rechaza sesión ausente, revocada o de otro usuario", () =>
            {
                var provider = new FakeIdentity(); var session = new AccountSession(provider, new MemorySession(), provider.Clock);
                IdentityReject("sign_in_required", () => session.SendPasswordChangeLinkAsync(CancellationToken.None));
                Login(session); provider.Uid = "another-account";
                IdentityReject("identity_mismatch", () => session.SendPasswordChangeLinkAsync(CancellationToken.None));
                provider.Uid = "account-one"; Login(session); provider.RejectRefresh = true;
                IdentityReject("session_expired", () => session.SendPasswordChangeLinkAsync(CancellationToken.None));
                Equal(0, provider.ResetCalls);
            });
            Check("Cambio por correo vuelve a comprobar proveedor y no crea contraseña para Google", () =>
            {
                var provider = new FakeIdentity(); var session = new AccountSession(provider, new MemorySession(), provider.Clock);
                Login(session); provider.PasswordProvider = false;
                IdentityReject("external_password", () => session.SendPasswordChangeLinkAsync(CancellationToken.None));
                Equal(0, provider.ResetCalls);
                var vm = new AccountViewModel(session, true, "", () => { }, () => { });
                Equal(false, vm.ChangePassword.CanExecute(null));
            });
            Check("Opciones de seguridad esperan comprobar la sesión recordada", () =>
            {
                var provider = new FakeIdentity(); var storage = new MemorySession(); var session = new AccountSession(provider, storage, provider.Clock);
                Login(session, true); var restored = new AccountSession(provider, storage, provider.Clock); restored.RestoreLocalSession();
                var vm = new AccountViewModel(restored, true, "", () => { }, () => { });
                Equal(false, vm.ChangePassword.CanExecute(null));
                restored.CheckIdentityAsync(CancellationToken.None).GetAwaiter().GetResult();
                Equal(true, vm.ChangePassword.CanExecute(null));
            });
            Check("Firebase distingue proveedores password, Google, ambos y ausencia de datos", () =>
            {
                foreach (var pair in new[] { "password", "google.com", "password,google.com", "" })
                {
                    var handler = new FirebaseHttp();
                    var providers = pair == "" ? "" : ",\"providerUserInfo\":[{\"providerId\":\"" + pair.Replace(",", "\"},{\"providerId\":\"") + "\"}]";
                    handler.Replies.Enqueue("{\"users\":[{\"localId\":\"user-one\",\"email\":\"a@example.com\"" + providers + "}]}");
                    using (var adapter = new FirebaseIdentityProvider("test-api-key", handler))
                    {
                        var identity = adapter.GetIdentityAsync("test-token", CancellationToken.None).GetAwaiter().GetResult();
                        Equal(pair.Contains("password"), identity.HasPasswordProvider);
                        Equal(pair.Contains("google.com"), identity.HasGoogleProvider);
                    }
                }
            });
            Check("Login valida antes de contactar al proveedor", () =>
            {
                var provider = new FakeIdentity(); var session = new AccountSession(provider, new MemorySession(), provider.Clock);
                Reject(() => session.AuthenticateAsync("sin-correo", "test-password", false, false, CancellationToken.None).GetAwaiter().GetResult());
                Reject(() => session.AuthenticateAsync("a@b.com", "corta", true, false, CancellationToken.None).GetAwaiter().GetResult());
                Equal(0, provider.LoginCalls);
            });
            Check("Sesión sin recordar no persiste credenciales", () =>
            {
                var provider = new FakeIdentity(); var storage = new MemorySession(); var session = new AccountSession(provider, storage, provider.Clock);
                Login(session); Equal(null, storage.Saved); Equal("account-one", session.Current.Uid);
            });
            Check("Renovaciones simultáneas utilizan una sola petición", () =>
            {
                var provider = new FakeIdentity(); var session = new AccountSession(provider, new MemorySession(), provider.Clock); Login(session);
                provider.Clock.Now = provider.Clock.Now.AddHours(2);
                Task.WhenAll(session.GetIdTokenAsync(CancellationToken.None), session.GetIdTokenAsync(CancellationToken.None)).GetAwaiter().GetResult();
                Equal(1, provider.RefreshCalls);
            });
            Check("Restaurar sesión permite abrir su espacio sin conexión", () =>
            {
                var provider = new FakeIdentity(); var storage = new MemorySession(); var original = new AccountSession(provider, storage, provider.Clock); Login(original, true);
                var restored = new AccountSession(provider, storage, provider.Clock); restored.RestoreLocalSession();
                Equal("account-one", restored.Current.Uid); Equal(true, restored.NeedsOnlineCheck); Equal(0, provider.RefreshCalls);
                restored.GetIdTokenAsync(CancellationToken.None).GetAwaiter().GetResult(); Equal(1, provider.RefreshCalls);
            });
            Check("Correo sin verificar no obtiene token para sincronizar", () =>
            {
                var provider = new FakeIdentity { Verified = false }; var session = new AccountSession(provider, new MemorySession(), provider.Clock); Login(session);
                IdentityReject("email_unverified", () => session.GetIdTokenAsync(CancellationToken.None));
                provider.Verified = true; session.CheckIdentityAsync(CancellationToken.None).GetAwaiter().GetResult();
                Equal("id-token", session.GetIdTokenAsync(CancellationToken.None).GetAwaiter().GetResult());
            });
            Check("Renovación de otra identidad no cambia de propietario", () =>
            {
                var provider = new FakeIdentity(); var storage = new MemorySession(); var session = new AccountSession(provider, storage, provider.Clock); Login(session, true);
                provider.Uid = "account-two";
                IdentityReject("identity_mismatch", () => session.CheckIdentityAsync(CancellationToken.None));
                Equal("account-one", session.Current.Uid); Equal(null, storage.Saved);
            });
            Check("Revocación descarta el token persistido y cierre conserva obras", () =>
            {
                var provider = new FakeIdentity(); var storage = new MemorySession(); var session = new AccountSession(provider, storage, provider.Clock); Login(session, true);
                provider.RejectRefresh = true; IdentityReject("session_expired", () => session.CheckIdentityAsync(CancellationToken.None)); Equal(null, storage.Saved);
                session.SignOutAsync(CancellationToken.None).GetAwaiter().GetResult(); Equal(null, session.Current);
            });
            Check("DPAPI protege sesión y la vincula al proyecto", () =>
            {
                var file = Path.Combine(root, "identity", "test.session"); var storage = new ProtectedSessionStore(file, "project-one");
                storage.Save(new RememberedSession { Uid = "account-one", Email = "test@example.com", RefreshToken = "secret-refresh-token" });
                Equal(false, Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("secret-refresh-token"));
                Equal("secret-refresh-token", storage.Read().RefreshToken);
                IdentityReject("session_unreadable", () => Task.Run(() => new ProtectedSessionStore(file, "project-two").Read()));
                storage.Clear(); Equal(null, storage.Read());
            });
            Check("Espacios SQLite separados por proyecto y UID sin traversal", () =>
            {
                var a = AccountWorkspace.DatabasePath(root, "project-one", "../account");
                var b = AccountWorkspace.DatabasePath(root, "project-one", "another");
                var c = AccountWorkspace.DatabasePath(root, "project-two", "../account");
                Equal(false, a == b || a == c); Equal(true, a.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar));
                Equal(false, a.Contains(".."));
                var first = new Trazal.Data.LocalStore(a); var second = new Trazal.Data.LocalStore(b);
                first.SaveWork(new Trazal.Core.Work { Title = "Solo cuenta A", Type = Trazal.Core.Work.Types[0] });
                Equal(1, first.GetWorks().Count); Equal(0, second.GetWorks().Count);
            });
            Check("Formulario exige configuración y confirmación coincidente", () =>
            {
                var vm = new AccountViewModel(null, false, "Pendiente", () => { }, () => { });
                vm.Email = "test@example.com"; vm.Password = "test-password"; Equal(false, vm.Submit.CanExecute(null));
                var provider = new FakeIdentity(); vm = new AccountViewModel(new AccountSession(provider, new MemorySession(), provider.Clock), true, "", () => { }, () => { });
                vm.RegisterMode.Execute(null); vm.Email = "test@example.com"; vm.Password = "test-password"; vm.Confirmation = "otro-password";
                Equal(false, vm.Submit.CanExecute(null)); vm.Confirmation = "test-password"; Equal(true, vm.Submit.CanExecute(null));
            });
            Check("Adaptador Firebase envía login y comprueba identidad vía lookup", () =>
            {
                var handler = new FirebaseHttp();
                handler.Replies.Enqueue("{\"localId\":\"user-one\",\"idToken\":\"id-token\",\"refreshToken\":\"refresh-token\",\"expiresIn\":\"3600\"}");
                handler.Replies.Enqueue("{\"users\":[{\"localId\":\"user-one\",\"email\":\"a@example.com\",\"emailVerified\":true}]}");
                using (var provider = new FirebaseIdentityProvider("test-api-key", handler))
                {
                    var result = provider.SignInAsync("a@example.com", "secret-password", CancellationToken.None).GetAwaiter().GetResult();
                    Equal("user-one", result.Identity.Uid); Equal(true, result.Identity.EmailVerified);
                    Equal(true, handler.Paths[0].Contains("accounts:signInWithPassword")); Equal(true, handler.Paths[1].Contains("accounts:lookup"));
                    Equal(false, handler.Paths[0].Contains("secret-password")); Equal(true, handler.Bodies[0].Contains("returnSecureToken"));
                }
            });
            Check("Recuperación no revela si el correo existe", () =>
            {
                var handler = new FirebaseHttp { Status = HttpStatusCode.BadRequest }; handler.Replies.Enqueue("{\"error\":{\"message\":\"EMAIL_NOT_FOUND\"}}");
                using (var provider = new FirebaseIdentityProvider("test-api-key", handler)) provider.SendPasswordResetAsync("a@example.com", CancellationToken.None).GetAwaiter().GetResult();
            });
            Check("Registro y verificación usan los endpoints Firebase correctos", () =>
            {
                var handler = new FirebaseHttp();
                handler.Replies.Enqueue("{\"localId\":\"user-one\",\"idToken\":\"id-token\",\"refreshToken\":\"refresh-token\",\"expiresIn\":\"3600\"}");
                handler.Replies.Enqueue("{\"users\":[{\"localId\":\"user-one\",\"email\":\"a@example.com\",\"emailVerified\":false}]}");
                handler.Replies.Enqueue("{}");
                using (var provider = new FirebaseIdentityProvider("test-api-key", handler))
                {
                    var result = provider.RegisterAsync("a@example.com", "test-password", CancellationToken.None).GetAwaiter().GetResult();
                    Equal(false, result.Identity.EmailVerified);
                    provider.SendVerificationAsync(result.IdToken, CancellationToken.None).GetAwaiter().GetResult();
                    Equal(true, handler.Paths[0].Contains("accounts:signUp")); Equal(true, handler.Bodies[2].Contains("VERIFY_EMAIL"));
                }
            });
            Check("Renovación usa formulario y rota el refresh token", () =>
            {
                var handler = new FirebaseHttp();
                handler.Replies.Enqueue("{\"user_id\":\"user-one\",\"id_token\":\"new-id-token\",\"refresh_token\":\"rotated-refresh\",\"expires_in\":\"3600\"}");
                handler.Replies.Enqueue("{\"users\":[{\"localId\":\"user-one\",\"email\":\"a@example.com\",\"emailVerified\":true}]}");
                using (var provider = new FirebaseIdentityProvider("test-api-key", handler))
                {
                    var result = provider.RefreshAsync("old+refresh", CancellationToken.None).GetAwaiter().GetResult();
                    Equal("rotated-refresh", result.RefreshToken); Equal("new-id-token", result.IdToken);
                    Equal(true, handler.Paths[0].StartsWith("https://securetoken.googleapis.com/v1/token"));
                    Equal(true, handler.Bodies[0].Contains("grant_type=refresh_token")); Equal(true, handler.Bodies[0].Contains("old%2Brefresh"));
                }
            });
            Check("Error Firebase no expone respuesta ni credenciales", () =>
            {
                var handler = new FirebaseHttp { Status = HttpStatusCode.BadRequest }; handler.Replies.Enqueue("{\"error\":{\"message\":\"UNKNOWN secret-value\"}}");
                using (var provider = new FirebaseIdentityProvider("test-api-key", handler))
                {
                    try { provider.SignInAsync("a@example.com", "secret-password", CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Error aceptado"); }
                    catch (IdentityException ex) { Equal(false, ex.Message.Contains("secret")); }
                }
            });
        }
        private sealed class FakeGoogle : IGoogleAuthorization
        {
            public Task<string> AuthorizeAsync(CancellationToken cancellation) { cancellation.ThrowIfCancellationRequested(); return Task.FromResult("google-token"); }
        }
        private static Dictionary<string, string> OAuthFields(string query)
        {
            var fields = new Dictionary<string, string>();
            foreach (var part in query.TrimStart('?').Split('&'))
            {
                var pair = part.Split(new[] { '=' }, 2);
                fields.Add(Uri.UnescapeDataString(pair[0]), Uri.UnescapeDataString(pair[1].Replace("+", " ")));
            }
            return fields;
        }
        private static void GoogleIdentityTests()
        {
            Check("Google usa la misma sesión Firebase y persistencia opcional", () =>
            {
                var provider = new FakeIdentity(); var storage = new MemorySession();
                var session = new AccountSession(provider, storage, provider.Clock);
                session.AuthenticateGoogleAsync(new FakeGoogle(), true, CancellationToken.None).GetAwaiter().GetResult();
                Equal(provider.Uid, session.Current.Uid); Equal("refresh-token", storage.Saved.RefreshToken);
                session.AuthenticateGoogleAsync(new FakeGoogle(), false, CancellationToken.None).GetAwaiter().GetResult();
                Equal(true, storage.Saved == null);
                var vm = new AccountViewModel(session, true, "", () => { }, () => { }, null, new FakeGoogle());
                Equal(false, vm.GoogleSignIn.CanExecute(null));
            });
            Check("Un campo vacío es una indicación y verificar el correo solo se ofrece si falta", () =>
            {
                var provider = new FakeIdentity(); var session = new AccountSession(provider, new MemorySession(), provider.Clock);
                var form = new AccountViewModel(session, true, "", () => { }, () => { });
                Equal(true, form.HasValidationMessage); Equal(true, form.MessageIsHint);
                form.Email = "sin-arroba";
                Equal(true, form.HasValidationMessage); Equal(false, form.MessageIsHint);
                session.AuthenticateAsync("a@b.com", "password", false, false, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
                var account = new AccountViewModel(session, true, "", () => { }, () => { });
                Equal(session.Current.EmailVerified, account.IsVerified); Equal(!account.IsVerified, account.NeedsVerification);
            });
            Check("Google no requiere campos de contraseña y falta de configuración deshabilita botón", () =>
            {
                var provider = new FakeIdentity(); var session = new AccountSession(provider, new MemorySession(), provider.Clock);
                var pending = new AccountViewModel(session, true, "", () => { }, () => { });
                Equal(false, pending.GoogleSignIn.CanExecute(null));
                var ready = new AccountViewModel(session, true, "", () => { }, () => { }, null, new FakeGoogle());
                Equal(true, ready.GoogleSignIn.CanExecute(null)); Equal(false, ready.Submit.CanExecute(null));
            });
            Check("Firebase intercambia Google por identidad verificada sin persistir credencial Google", () =>
            {
                var handler = new FirebaseHttp();
                handler.Replies.Enqueue("{\"localId\":\"user-one\",\"idToken\":\"firebase-token\",\"refreshToken\":\"firebase-refresh\",\"expiresIn\":\"3600\"}");
                handler.Replies.Enqueue("{\"users\":[{\"localId\":\"user-one\",\"email\":\"a@example.com\",\"emailVerified\":true}]}");
                using (var provider = new FirebaseIdentityProvider("test-api-key", handler))
                {
                    var result = provider.SignInGoogleAsync("google-token", CancellationToken.None).GetAwaiter().GetResult();
                    Equal("firebase-token", result.IdToken); Equal("firebase-refresh", result.RefreshToken);
                    Equal(true, handler.Paths[0].Contains("accounts:signInWithIdp"));
                    Equal(true, handler.Bodies[0].Contains("providerId=google.com")); Equal(true, result.Identity.EmailVerified);
                }
            });
            Check("OAuth navegador exige state correcto y PKCE S256 en callback loopback real", () =>
            {
                var handler = new FirebaseHttp(); handler.Replies.Enqueue("{\"id_token\":\"google-token\"}");
                Dictionary<string, string> auth = null; Task browser = null;
                using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (var google = new GoogleDesktopAuthorization("test.apps.googleusercontent.com", "desktop-secret", url =>
                {
                    var uri = new Uri(url); Equal("accounts.google.com", uri.Host); auth = OAuthFields(uri.Query);
                    Equal("S256", auth["code_challenge_method"]); Equal("openid email", auth["scope"]);
                    browser = Task.Run(async () =>
                    {
                        using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }))
                        {
                            using (var wrong = await http.GetAsync(auth["redirect_uri"] + "?state=wrong&code=wrong")) Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
                            using (var good = await http.GetAsync(auth["redirect_uri"] + "?state=" + auth["state"] + "&code=test-code"))
                            {
                                Equal(HttpStatusCode.OK, good.StatusCode);
                                Equal(false, (await good.Content.ReadAsStringAsync()).Contains("test-code"));
                            }
                        }
                    });
                    browser.ContinueWith(_ => stop.Cancel(), TaskContinuationOptions.OnlyOnFaulted);
                }, handler))
                {
                    try { Equal("google-token", google.AuthorizeAsync(stop.Token).GetAwaiter().GetResult()); }
                    catch { if (browser?.IsFaulted == true) browser.GetAwaiter().GetResult(); throw; }
                    browser.GetAwaiter().GetResult();
                    var body = OAuthFields(handler.Bodies[0]); Equal("test-code", body["code"]);
                    Equal(auth["redirect_uri"], body["redirect_uri"]); Equal("desktop-secret", body["client_secret"]);
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                        Equal(auth["code_challenge"], Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(body["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
                    Equal("https://oauth2.googleapis.com/token", handler.Paths[0]);
                }
            });
            Check("Cancelar Google cierra el listener sin intercambiar credenciales", () =>
            {
                var handler = new FirebaseHttp();
                using (var stop = new CancellationTokenSource())
                using (var google = new GoogleDesktopAuthorization("test.apps.googleusercontent.com", "desktop-secret", _ => stop.Cancel(), handler))
                {
                    try { google.AuthorizeAsync(stop.Token).GetAwaiter().GetResult(); throw new Exception("No canceló"); }
                    catch (OperationCanceledException) { Equal(0, handler.Paths.Count); }
                }
            });
        }
        private static void PreviewIdentityQa(string folder)
        {
            var store = ReportFixture(folder);
            var app = new System.Windows.Application();
            foreach (var name in new[] { "Styles.xaml", "DateControls.xaml" })
                app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary { Source = new Uri("/Trazal;component/" + name, UriKind.Relative) });
            var shell = new Trazal.Desktop.ShellViewModel(store); Trazal.Desktop.Theme.Apply("Claro"); shell.ShowAccount.Execute(null);
            app.Run(new Trazal.Desktop.MainWindow { DataContext = shell, Title = "Trazal · Revisión de acceso", Width = 1100, Height = 820, ShowActivated = false });
        }
    }
}
