using System;
using Newtonsoft.Json;
#if ARTERRA_RELEASE_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
using UnityEngine;
using Steamworks;
#endif

namespace Arterra.Core.Network {
    [Serializable]
    public class NetworkSettings : ICloneable {
        private const string AlphaServiceUrl = "https://alpha.api.playarterra.com";

        [UISetting(Alias = "Service URL Override", Message = "Enable to use a custom 3P server running Arterra's discovery protocol")]
        [JsonConverter(typeof(ServiceUrlConverter))]
        public Optional<string> ServiceUrl;
        //Whether or not the server will send map and entity data
        //To the client even if it isn't dirty (modified).
        public bool Authoritative = false; 
        public int MaxPlayers = 4;

        public object Clone() => MemberwiseClone();

        public bool ShouldSerializeServiceUrl() => ServiceUrl.Enabled;

        internal string ResolveServiceUrl() {
            if (ServiceUrl.Enabled && !string.IsNullOrWhiteSpace(ServiceUrl.Value))
                return ServiceUrl.Value.Trim().TrimEnd('/');

#if ARTERRA_RELEASE_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
            return automaticServiceUrl ??= ServiceUrlForBranch(GetSteamBranch());
#else
            return AlphaServiceUrl;
#endif
        }

#if ARTERRA_RELEASE_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
        private static string automaticServiceUrl;

        internal static string ServiceUrlForBranch(string branch) => branch?.ToLowerInvariant() switch {
            "alpha" => AlphaServiceUrl,
            "beta" => "https://beta.api.playarterra.com",
            _ => "https://api.playarterra.com",
        };

        private static string GetSteamBranch() {
            try {
                if (!SteamAPI.Init()) return null;
                try {
                    return SteamApps.GetCurrentBetaName(out string branch, 128) ? branch : null;
                } finally {
                    SteamAPI.Shutdown();
                }
            } catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) {
                Debug.LogWarning($"Could not read the Steam branch. {exception.Message}");
            }
            return null;
        }
#endif

        private sealed class ServiceUrlConverter : JsonConverter<Optional<string>> {
            public override bool CanWrite => false;

            public override Optional<string> ReadJson(JsonReader reader, Type objectType, Optional<string> existingValue,
                bool hasExistingValue, JsonSerializer serializer) {
                if (reader.TokenType == JsonToken.Null) return default;
                if (reader.TokenType != JsonToken.String) return serializer.Deserialize<Optional<string>>(reader);

                string url = (string)reader.Value;
                // Older world settings could serialize the hardcoded alpha default as a plain string.
                return string.IsNullOrWhiteSpace(url)
                    || string.Equals(url.Trim().TrimEnd('/'), AlphaServiceUrl, StringComparison.OrdinalIgnoreCase)
                    ? default : new Optional<string>(url);
            }

            public override void WriteJson(JsonWriter writer, Optional<string> value, JsonSerializer serializer) =>
                throw new NotSupportedException();
        }
    }
}
