using Newtonsoft.Json.Linq;

/// <summary>
/// Reading Spotify's answers safely. Spotify sends null where a part does not apply (no playlist behind a
/// song from your PC, no link for a local file), and reaching into a null with ["name"] throws. Get gives
/// null instead, so a missing part reads as empty and the page still draws.
/// </summary>
static class Json
{
    /// <summary>The part called <paramref name="key"/>, or null when there is no such part or this is not an object.</summary>
    public static JToken? Get(this JToken? token, string key) => token is JObject o ? o[key] : null;
}
