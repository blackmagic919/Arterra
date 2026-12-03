using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Arterra.Core.Network.Service;
using Newtonsoft.Json;
using UnityEngine;

namespace Arterra.Core.Network.Authentication {
    /// <summary>Direct provider login. Only GameService issues the identity used by multiplayer.</summary>
    public static class ClientAuthentication {
        private const string LocalProfileKey = "Arterra.LocalProfileId";
        private static readonly SemaphoreSlim authentication = new(1, 1);
        private static string serviceUrl;
        private static SavedAccount account;
        public static event Action Changed;
        public static string DisplayName => account?.Login?.DisplayName;
        public static string Provider => account?.Provider ?? "anonymous";
        public static Guid? UserId => account?.Login?.UserId;

        public static AccountId LocalProfile {
            get {
                string id = PlayerPrefs.GetString(LocalProfileKey, "");
                if (string.IsNullOrEmpty(id)) {
                    id = Guid.NewGuid().ToString("N");
                    PlayerPrefs.SetString(LocalProfileKey, id);
                    PlayerPrefs.Save();
                }
                return new AccountId("Local", id);
            }
        }
        // Offline saves belong to this installation, independently of the selected login provider.
        public static AccountId LocalAccount => LocalProfile;
        internal static Guid? GetUserId(string url) => serviceUrl == url ? UserId : null;
        private static string DirectoryPath => Path.Combine(Application.persistentDataPath, "Authentication");

        public static async Task RestoreAccountAsync(GameServiceClient service, CancellationToken token = default) {
            await authentication.WaitAsync(token);
            try { RestoreAccount(service); }
            finally { authentication.Release(); }
        }

        private static void RestoreAccount(GameServiceClient service) {
            if (serviceUrl == service.BaseUrl) return;
            string file = AccountPath(service.BaseUrl);
            var loaded = File.Exists(file) ? JsonConvert.DeserializeObject<SavedAccount>(File.ReadAllText(file)) : null;
            account = loaded;
            serviceUrl = service.BaseUrl;
            Changed?.Invoke();
        }

        internal static async Task<LoginResponse> EnsureSignedInAsync(GameServiceClient service, CancellationToken token) {
            await authentication.WaitAsync(token);
            try {
                RestoreAccount(service);
                if (account?.Login != null && account.Login.ExpiresAt > DateTimeOffset.UtcNow.AddSeconds(30)) return account.Login;
                if (account == null || account.Provider == "anonymous") {
                    var login = await service.ExchangeLoginAsync(new { anonymous = new { secret = GuestSecret() } }, token);
                    Commit(service, new SavedAccount { Provider = "anonymous", Login = login });
                } else {
                    if (string.IsNullOrEmpty(account.Login?.RefreshToken)) throw new InvalidOperationException("Please sign in again from the account panel.");
                    var provider = await GetProvider(service, account.Provider, token);
                    if (provider.ClientId != account.ClientId) throw new InvalidOperationException("Login configuration changed. Please sign in again.");
                    var renewed = await service.ExchangeLoginAsync(Credential(provider.Name, new { refreshToken = account.Login.RefreshToken }), token);
                    if (renewed.UserId != account.Login.UserId) throw new InvalidOperationException("The refreshed account identity changed. Please sign in again.");
                    renewed.RefreshToken ??= account.Login.RefreshToken;
                    Commit(service, new SavedAccount {
                        Provider = provider.Name, ClientId = provider.ClientId, Login = renewed
                    });
                }
                return account.Login;
            } finally { authentication.Release(); }
        }

        public static async Task SignInAsync(GameServiceClient service, string providerName, CancellationToken token) {
            await authentication.WaitAsync(token);
            bool background = Application.runInBackground;
            try {
                var provider = await GetProvider(service, providerName, token);
                string verifier = RandomSecret();
                string state = RandomSecret();
                string nonce = RandomSecret();
                using var listener = BindCallback(provider.CallbackHost, out string redirect);
                token.ThrowIfCancellationRequested();
                Application.runInBackground = true;
                var parameters = new Dictionary<string, string>(provider.AuthorizationParameters ?? new Dictionary<string, string>()) {
                    ["client_id"] = provider.ClientId, ["redirect_uri"] = redirect,
                    ["response_type"] = "code", ["scope"] = provider.Scope,
                    ["state"] = state, ["nonce"] = nonce,
                    ["code_challenge"] = Challenge(verifier), ["code_challenge_method"] = "S256"
                };
                Application.OpenURL(provider.AuthorizationEndpoint + "?" + FormQuery(parameters));
                string code = await ReceiveCode(listener, state, token);
                var result = await service.ExchangeLoginAsync(Credential(provider.Name, new {
                    code, codeVerifier = verifier, redirectUri = redirect, nonce
                }), token);
                token.ThrowIfCancellationRequested();
                Commit(service, new SavedAccount {
                    Provider = provider.Name, ClientId = provider.ClientId,
                    Login = result
                });
            } finally {
                Application.runInBackground = background;
                authentication.Release();
            }
        }

        private static async Task<LoginProvider> GetProvider(GameServiceClient service, string name, CancellationToken token) {
            var providers = await service.GetLoginProvidersAsync(token);
            var provider = providers?.SingleOrDefault(value => value.Name == name);
            if (provider == null) throw new InvalidOperationException($"{name} sign-in is not configured on this GameService yet.");
            if (!Uri.TryCreate(provider.AuthorizationEndpoint, UriKind.Absolute, out var authorization)
                || authorization.Scheme != "https" || string.IsNullOrWhiteSpace(provider.ClientId))
                throw new InvalidOperationException("GameService returned an invalid login configuration.");
            return provider;
        }

        private static HttpListener BindCallback(string host, out string redirect) {
#if !UNITY_EDITOR && !UNITY_STANDALONE
            throw new PlatformNotSupportedException("Browser login currently supports desktop builds and the Unity editor.");
#else
            if (host != "127.0.0.1" && host != "localhost") throw new InvalidOperationException("Login callbacks must use loopback.");
            for (int attempt = 0; attempt < 10; attempt++) {
                var reservation = new TcpListener(IPAddress.Loopback, 0);
                reservation.Start();
                int port = ((IPEndPoint)reservation.LocalEndpoint).Port;
                reservation.Stop();
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://{host}:{port}/");
                try {
                    listener.Start();
                    redirect = $"http://{host}:{port}/callback";
                    return listener;
                } catch (HttpListenerException) { listener.Close(); }
            }
            throw new InvalidOperationException("Could not open a local browser callback.");
#endif
        }

        private static async Task<string> ReceiveCode(HttpListener listener, string state, CancellationToken token) {
            using var registration = token.Register(listener.Close);
            try {
                while (true) {
                    token.ThrowIfCancellationRequested();
                    var context = await listener.GetContextAsync();
                    var request = context.Request;
                    if (!IPAddress.IsLoopback(request.RemoteEndPoint.Address) || request.HttpMethod != "GET"
                        || request.Url.AbsolutePath != "/callback" || request.QueryString.GetValues("state")?.Length != 1
                        || request.QueryString["state"] != state) {
                        context.Response.StatusCode = 400;
                        context.Response.Close();
                        continue;
                    }
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    context.Response.Headers["Cache-Control"] = "no-store";
                    context.Response.Headers["Referrer-Policy"] = "no-referrer";
                    byte[] message = Encoding.UTF8.GetBytes("You can return to Arterra and close this window.");
                    context.Response.ContentLength64 = message.Length;
                    try { await context.Response.OutputStream.WriteAsync(message, 0, message.Length, token); }
                    finally { context.Response.Close(); }
                    if (!string.IsNullOrEmpty(request.QueryString["error"])) throw ProviderError(request.QueryString["error"], "authorization");
                    if (request.QueryString.GetValues("code")?.Length != 1 || string.IsNullOrWhiteSpace(request.QueryString["code"]))
                        throw new InvalidOperationException("The login callback did not contain an authorization code.");
                    return request.QueryString["code"];
                }
            } catch (Exception) when (token.IsCancellationRequested) {
                throw new OperationCanceledException(token);
            }
        }

        internal static InvalidOperationException ProviderError(string error, string stage) {
            // Only an OAuth error identifier is reported. Never log the response body or callback URL.
            string code = !string.IsNullOrEmpty(error) && error.Length <= 64
                && error.All(character => character >= 'a' && character <= 'z' || character == '_')
                ? error : "unknown_error";
            string reason = code switch {
                "access_denied" => "The provider denied access or sign-in was canceled.",
                "invalid_scope" => "The requested login scopes are not enabled for this OAuth application.",
                "invalid_client" => "The provider rejected the OAuth client configuration.",
                "unauthorized_client" => "This OAuth application is not authorized for the requested login flow.",
                "invalid_request" => "The provider rejected the login request parameters. Check the application's redirect and scope configuration.",
                "invalid_grant" => "The authorization code or refresh token was rejected. Please sign in again.",
                "consent_required" => "The provider requires account consent before continuing.",
                "provider_unavailable" => "This sign-in provider is not configured on GameService.",
                _ => "The identity provider could not complete this login."
            };
            return new InvalidOperationException($"{reason} OAuth {stage}: {code}.");
        }

        private static object Credential(string provider, object credential) =>
            new Dictionary<string, object> { [provider] = credential };

        private static void Commit(GameServiceClient service, SavedAccount value) {
            if (value.Login == null || value.Login.UserId == Guid.Empty || value.Login.SessionToken?.Length != 64
                || value.Login.ExpiresAt <= DateTimeOffset.UtcNow)
                throw new InvalidOperationException("GameService returned an invalid login.");
            Directory.CreateDirectory(DirectoryPath);
            string path = AccountPath(service.BaseUrl);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonConvert.SerializeObject(value, GameServiceClient.Json));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
            account = value;
            serviceUrl = service.BaseUrl;
            Changed?.Invoke();
        }

        private static string AccountPath(string url) => Path.Combine(DirectoryPath, Challenge(url) + ".json");
        private static string GuestSecret() {
            Directory.CreateDirectory(DirectoryPath);
            string path = Path.Combine(DirectoryPath, "Guest.key");
            if (File.Exists(path)) return File.ReadAllText(path);
            string secret = RandomSecret();
            File.WriteAllText(path, secret);
            return secret;
        }

        private static string RandomSecret() {
            var bytes = new byte[32];
            using var random = RandomNumberGenerator.Create();
            random.GetBytes(bytes);
            return Base64Url(bytes);
        }
        private static string Challenge(string value) {
            using var hash = SHA256.Create();
            return Base64Url(hash.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }
        private static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        private static string FormQuery(Dictionary<string, string> values) => string.Join("&", values.Select(value =>
            Uri.EscapeDataString(value.Key) + "=" + (value.Key == "scope"
                // Unity's authorization endpoint requires literal semicolon scope separators, as its SDK sends them.
                ? Uri.EscapeDataString(value.Value).Replace("%3B", ";")
                : Uri.EscapeDataString(value.Value))));
        private sealed class SavedAccount {
            public string Provider;
            public string ClientId;
            public LoginResponse Login;
        }
    }
}
