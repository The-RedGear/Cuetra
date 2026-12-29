using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;
using Cuetra.Core.Voice;
using Cuetra.Core.Voice.Services;

namespace Cuetra.Core.Tests;

/// <summary>Stands in for every voice service: answers by host and path, and keeps what was sent.</summary>
sealed class FakeServices : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body)> Seen { get; } = new();
    public Func<HttpRequestMessage, string, HttpResponseMessage> Answer { get; set; } = (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        lock (Seen) Seen.Add((request, body));
        return Answer(request, body);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    public static HttpResponseMessage Bytes(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
    public static byte[] Wav(int rate = 16000) => new SpeechAudio(new byte[] { 1, 0, 2, 0, 3, 0, 4, 0 }, rate, 1, 16).ToWav();
}

public class VoiceServicesTests : IDisposable
{
    readonly TempUserData _data = new();
    readonly FakeServices _fake = new();
    readonly ActivityLog _activity = new();
    readonly SecretStore _secrets;
    readonly VoiceServices _services;

    public VoiceServicesTests()
    {
        _secrets = new SecretStore(_data.Paths.Secrets);
        _services = new VoiceServices(_data.Paths.Voice, _secrets, _activity, new HttpClient(_fake));
    }

    public void Dispose() => _data.Dispose();

    static VoiceAlias Voice(string engine, string id, int speed = 0, int pitch = 0) => new() { Name = "Test", Engine = engine, EngineVoice = id, Speed = speed, Pitch = pitch };
    VoiceService S(string id) => _services.Find(id)!;
    string Path(HttpRequestMessage r) => r.RequestUri!.AbsolutePath;

    [Fact]
    public void Has_every_service_Yaploq_had()
    {
        Assert.Equal(new[] { "elevenlabs", "azure", "google", "polly", "ttsmonster", "uberduck", "watson", "cereproc", "acapela", "voicestudio" },
            _services.All.Select(s => s.Id));
        Assert.All(_services.All, s => Assert.False(s.IsSetUp));
    }

    [Fact]
    public void Keys_go_to_SecretStore_and_never_into_the_settings_file()
    {
        _services.Save("azure", new Dictionary<string, string?> { ["key"] = "azure-secret-123", ["region"] = "westeurope" });
        var file = File.ReadAllText(System.IO.Path.Combine(_data.Paths.Voice, VoiceServices.FileName));
        Assert.DoesNotContain("azure-secret-123", file);
        Assert.Contains("westeurope", file);
        Assert.Equal("azure-secret-123", _secrets.Load("voice-azure-key"));
        Assert.True(S("azure").IsSetUp);
        Assert.Null(_services.PlainValue("azure", "key"));   // the dialog never reads a key back

        // Saving again with the key box empty keeps the key.
        _services.Save("azure", new Dictionary<string, string?> { ["key"] = "", ["region"] = "eastus" });
        Assert.Equal("azure-secret-123", _secrets.Load("voice-azure-key"));

        _services.Remove("azure");
        Assert.Null(_secrets.Load("voice-azure-key"));
        Assert.False(S("azure").IsSetUp);
    }

    [Fact]
    public async Task ElevenLabs_lists_voices_and_speaks_raw_pcm()
    {
        _services.Save("elevenlabs", new Dictionary<string, string?> { ["key"] = "el-key" });
        _fake.Answer = (r, body) => Path(r) switch
        {
            "/v1/voices" => FakeServices.Json("""{"voices":[{"voice_id":"v1","name":"Rachel","labels":{"accent":"american"}},{"voice_id":"","name":"skip"}]}"""),
            "/v1/text-to-speech/v1" => FakeServices.Bytes(new byte[] { 9, 0, 8, 0 }),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        Assert.Equal(1, await _services.RefreshAsync("elevenlabs"));
        Assert.Equal("Rachel", S("elevenlabs").Voices().Single().Name);
        Assert.Equal("el-key", _fake.Seen[0].Request.Headers.GetValues("xi-api-key").Single());

        var audio = await S("elevenlabs").SynthesizeAsync("Hello", Voice("elevenlabs", "v1"), default);
        Assert.Equal(16000, audio.SampleRate);
        Assert.Equal(new byte[] { 9, 0, 8, 0 }, audio.Pcm);
        Assert.Contains("output_format=pcm_16000", _fake.Seen[^1].Request.RequestUri!.Query);
        Assert.Equal("Hello", JsonNode.Parse(_fake.Seen[^1].Body)!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_turned_down_key_says_so_without_the_key_and_lands_in_Activity()
    {
        _services.Save("elevenlabs", new Dictionary<string, string?> { ["key"] = "el-key-secret" });
        _fake.Answer = (_, _) => FakeServices.Json("""{"detail":{"message":"Invalid API key"}}""", HttpStatusCode.Unauthorized);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _services.RefreshAsync("elevenlabs"));
        Assert.Contains("turned down your key", ex.Message);
        Assert.DoesNotContain("el-key-secret", ex.Message);
        Assert.Equal(ex.Message, _services.Problem("elevenlabs"));
        Assert.Contains(_activity.Snapshot(), e => e.Message.Contains("ElevenLabs") && !e.Message.Contains("el-key-secret"));
    }

    [Fact]
    public async Task Azure_sends_ssml_with_speed_and_pitch_to_the_region()
    {
        _services.Save("azure", new Dictionary<string, string?> { ["key"] = "k", ["region"] = "westus2" });
        _fake.Answer = (r, _) => Path(r) == "/cognitiveservices/v1" ? FakeServices.Bytes(FakeServices.Wav(24000))
            : FakeServices.Json("""[{"ShortName":"en-US-JennyNeural","LocalName":"Jenny","Locale":"en-US"}]""");
        await _services.RefreshAsync("azure");
        Assert.Equal("Jenny (en-US)", S("azure").Voices().Single().Name);
        var audio = await S("azure").SynthesizeAsync("Fish & chips", Voice("azure", "en-US-JennyNeural", speed: 10, pitch: -2), default);
        Assert.Equal(24000, audio.SampleRate);
        var (req, ssml) = _fake.Seen[^1];
        Assert.Equal("westus2.tts.speech.microsoft.com", req.RequestUri!.Host);
        Assert.Contains("name='en-US-JennyNeural'", ssml);
        Assert.Contains("rate='+100%'", ssml);
        Assert.Contains("pitch='-10%'", ssml);
        Assert.Contains("Fish &amp; chips", ssml);
    }

    [Fact]
    public async Task Google_uses_the_key_header_and_reads_linear16()
    {
        _services.Save("google", new Dictionary<string, string?> { ["key"] = "g-key" });
        _fake.Answer = (r, _) => Path(r).EndsWith("/voices")
            ? FakeServices.Json("""{"voices":[{"name":"en-US-Neural2-A","languageCodes":["en-US"]}]}""")
            : FakeServices.Json($$"""{"audioContent":"{{Convert.ToBase64String(FakeServices.Wav(24000))}}"}""");
        await _services.RefreshAsync("google");
        var v = S("google").Voices().Single();
        Assert.Equal("en-US-Neural2-A|en-US", v.Id);
        var audio = await S("google").SynthesizeAsync("Hi", Voice("google", v.Id, pitch: 3), default);
        Assert.Equal(24000, audio.SampleRate);
        var (req, body) = _fake.Seen[^1];
        Assert.Equal("g-key", req.Headers.GetValues("X-Goog-Api-Key").Single());
        Assert.DoesNotContain("g-key", req.RequestUri!.ToString());
        Assert.Equal(6.0, JsonNode.Parse(body)!["audioConfig"]!["pitch"]!.GetValue<double>());
    }

    [Fact]
    public void Amazon_signature_matches_the_AWS_example()
    {
        // The worked example from AWS's Signature Version 4 documentation (IAM ListUsers).
        var headers = new Dictionary<string, string> { ["content-type"] = "application/x-www-form-urlencoded; charset=utf-8", ["host"] = "iam.amazonaws.com" };
        var auth = AwsSigV4.Sign("GET", "/", "Action=ListUsers&Version=2010-05-08", headers, [], "AKIDEXAMPLE", "wJalrXUtnFEMI/K7MDENG+bPxRfiCYEXAMPLEKEY",
            "us-east-1", "iam", new DateTime(2015, 8, 30, 12, 36, 0, DateTimeKind.Utc), out var date);
        Assert.Equal("20150830T123600Z", date);
        Assert.Equal("AWS4-HMAC-SHA256 Credential=AKIDEXAMPLE/20150830/us-east-1/iam/aws4_request, SignedHeaders=content-type;host;x-amz-date, " +
                     "Signature=5d672d79c15b13162d9279b0855cfba6789a8edb4c82c400e06b5924a6f2b5d7", auth);
    }

    [Fact]
    public async Task Polly_pages_through_voices_and_speaks_pcm()
    {
        _services.Save("polly", new Dictionary<string, string?> { ["access"] = "AKID", ["secret"] = "SECRET", ["region"] = "eu-west-1" });
        var page = 0;
        _fake.Answer = (r, _) => Path(r) == "/v1/speech" ? FakeServices.Bytes(new byte[] { 5, 0, 6, 0, 7 })
            : page++ == 0 ? FakeServices.Json("""{"Voices":[{"Id":"Joanna","Name":"Joanna","LanguageCode":"en-US","SupportedEngines":["standard","neural"]}],"NextToken":"t/2"}""")
            : FakeServices.Json("""{"Voices":[{"Id":"Hans","Name":"Hans","LanguageCode":"de-DE","SupportedEngines":["standard"]}]}""");
        Assert.Equal(2, await _services.RefreshAsync("polly"));
        Assert.Equal("NextToken=t%2F2", _fake.Seen[1].Request.RequestUri!.Query.TrimStart('?'));
        var joanna = S("polly").Voices().First(v => v.Id.StartsWith("Joanna"));
        Assert.Equal("Joanna|neural", joanna.Id);

        var audio = await S("polly").SynthesizeAsync("Hi", Voice("polly", joanna.Id, speed: -10), default);
        Assert.Equal(new byte[] { 5, 0, 6, 0 }, audio.Pcm);   // an odd last byte is dropped
        var (req, body) = _fake.Seen[^1];
        Assert.Equal("polly.eu-west-1.amazonaws.com", req.RequestUri!.Host);
        Assert.StartsWith("AWS4-HMAC-SHA256 Credential=AKID/", req.Headers.GetValues("Authorization").Single());
        Assert.Contains("/eu-west-1/polly/aws4_request", req.Headers.GetValues("Authorization").Single());
        var json = JsonNode.Parse(body)!;
        Assert.Equal("neural", json["Engine"]!.GetValue<string>());
        Assert.Equal("ssml", json["TextType"]!.GetValue<string>());
        Assert.Contains("rate=\"50%\"", json["Text"]!.GetValue<string>());
    }

    [Fact]
    public async Task TtsMonster_overlay_link_lists_voices_and_downloads_the_clip()
    {
        _services.Save("ttsmonster", new Dictionary<string, string?> { ["overlay"] = "https://tts.monster/overlay/user42/key99" });
        Assert.True(S("ttsmonster").IsSetUp);
        _fake.Answer = (r, body) => r.RequestUri!.Host switch
        {
            "wutface.tts.monster" => FakeServices.Json("""{"message":{"voices":["brian"],"customVoices":[{"name":"robo"}]}}"""),
            "us-central1-tts-monster.cloudfunctions.net" => FakeServices.Json("""{"data":{"link":"https://cdn.example/clip.wav"}}"""),
            "cdn.example" => FakeServices.Bytes(FakeServices.Wav()),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        await _services.RefreshAsync("ttsmonster");
        Assert.Equal(new[] { "Brian", "Robo (custom)" }, S("ttsmonster").Voices().Select(v => v.Name).OrderBy(n => n));
        Assert.Contains("user42", _fake.Seen[0].Body);
        var audio = await S("ttsmonster").SynthesizeAsync("Hello chat", Voice("ttsmonster", "brian"), default);
        Assert.Equal(16000, audio.SampleRate);
        Assert.Contains("brian: Hello chat", _fake.Seen[1].Body);
    }

    [Fact]
    public async Task UberDuck_Watson_CereProc_Acapela_and_VoiceStudio_each_speak()
    {
        _services.Save("uberduck", new Dictionary<string, string?> { ["key"] = "u" });
        _services.Save("watson", new Dictionary<string, string?> { ["key"] = "w", ["url"] = "https://api.us-south.text-to-speech.watson.cloud.ibm.com/instances/abc" });
        _services.Save("cereproc", new Dictionary<string, string?> { ["user"] = "me", ["password"] = "pw" });
        _services.Save("acapela", new Dictionary<string, string?> { ["account"] = "acc", ["password"] = "pw", ["voices"] = "ryan22k, Ella22k" });
        _services.Save("voicestudio", new Dictionary<string, string?> { ["url"] = "http://127.0.0.1:3900" });
        var tokens = 0;
        _fake.Answer = (r, body) => (r.RequestUri!.Host, Path(r)) switch
        {
            ("api.uberduck.ai", "/v1/text-to-speech") => FakeServices.Json("""{"audio_url":"https://files.example/u.wav"}"""),
            (_, "/instances/abc/v1/synthesize") => FakeServices.Bytes(FakeServices.Wav(22050)),
            ("api.cerevoice.com", "/v2/auth") => FakeServices.Json($$"""{"access_token":"tok{{++tokens}}"}"""),
            // The first token has run out: CereProc turns it down, Cuetra signs in again.
            ("api.cerevoice.com", "/v2/speak") => r.Headers.Authorization!.Parameter == "tok1" ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : FakeServices.Bytes(FakeServices.Wav()),
            ("vaas.acapela-cloud.com", _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("res=OK&snd_url=https%3A%2F%2Ffiles.example%2Fa.wav") },
            ("127.0.0.1", "/v1/audio/speech") => FakeServices.Bytes(FakeServices.Wav(24000)),
            ("files.example", _) => FakeServices.Bytes(FakeServices.Wav()),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        Assert.Equal(16000, (await S("uberduck").SynthesizeAsync("a", Voice("uberduck", "u1"), default)).SampleRate);

        Assert.Equal(22050, (await S("watson").SynthesizeAsync("b", Voice("watson", "en-US_AllisonV3Voice", speed: 10), default)).SampleRate);
        var watson = _fake.Seen.Single(s => Path(s.Request).EndsWith("/synthesize")).Request;
        Assert.Contains("rate_percentage=100", watson.RequestUri!.Query);
        Assert.Equal("Basic", watson.Headers.Authorization!.Scheme);
        Assert.Equal("apikey:w", Encoding.UTF8.GetString(Convert.FromBase64String(watson.Headers.Authorization.Parameter!)));

        Assert.Equal(16000, (await S("cereproc").SynthesizeAsync("c", Voice("cereproc", "Heather"), default)).SampleRate);
        Assert.Equal(2, tokens);

        await _services.RefreshAsync("acapela");
        Assert.Equal(new[] { "Ella22k", "ryan22k" }, S("acapela").Voices().Select(v => v.Id));
        Assert.Equal(16000, (await S("acapela").SynthesizeAsync("d", Voice("acapela", "ryan22k"), default)).SampleRate);
        Assert.Contains("req_snd_id=Cuetra", _fake.Seen.Single(s => s.Request.RequestUri!.Host == "vaas.acapela-cloud.com").Body);

        Assert.Equal(24000, (await S("voicestudio").SynthesizeAsync("e", Voice("voicestudio", "narrator"), default)).SampleRate);
        Assert.Equal("wav", JsonNode.Parse(_fake.Seen[^1].Body)!["response_format"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_service_that_is_not_set_up_says_where_to_set_it_up()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => S("uberduck").SynthesizeAsync("hi", Voice("uberduck", "x"), default));
        Assert.Equal("UberDuck is not set up. Add your API key on Connections > Voice services.", ex.Message);
        Assert.Empty(_fake.Seen);
    }

    [Fact]
    public async Task Compressed_audio_without_a_decoder_fails_with_a_reason()
    {
        _services.Save("uberduck", new Dictionary<string, string?> { ["key"] = "u" });
        _fake.Answer = (r, _) => r.RequestUri!.Host == "files.example" ? FakeServices.Bytes("ID3mp3data"u8.ToArray()) : FakeServices.Json("""{"audio_url":"https://files.example/u.mp3"}""");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => S("uberduck").SynthesizeAsync("a", Voice("uberduck", "u1"), default));
        Assert.Contains("compressed audio", ex.Message);

        _services.Decoder = new StubDecoder();
        Assert.Equal(44100, (await S("uberduck").SynthesizeAsync("a", Voice("uberduck", "u1"), default)).SampleRate);
    }

    sealed class StubDecoder : IAudioDecoder
    {
        public SpeechAudio Decode(byte[] data) => new(new byte[4], 44100, 2, 16);
    }

    [Fact]
    public async Task The_queue_speaks_with_a_service_voice()
    {
        _services.Save("voicestudio", new Dictionary<string, string?> { ["url"] = "http://127.0.0.1:3900" });
        _fake.Answer = (_, _) => FakeServices.Bytes(FakeServices.Wav(24000));
        var store = new VoiceStore(_data.Paths.Voice, _activity);
        store.Save(new VoiceAlias { Name = "Narrator", Engine = "voicestudio", EngineVoice = "narrator" });
        await using var queue = new SpeechQueue(store, _activity, (_, _) => Task.CompletedTask, TimeProvider.System);
        foreach (var s in _services.All) queue.AddEngine(s);
        var output = new FakeOutput { AutoFinish = true };
        queue.Output = output;
        var m = queue.Speak(new SpeechAsk("[Narrator] Once upon a time"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SpeechStatus.Done, m.Status);
        Assert.Single(output.Played);
        Assert.Contains("Once upon a time", _fake.Seen.Single().Body);
    }

    [Fact]
    public void Wav_reader_converts_24_bit_and_float_samples()
    {
        static byte[] Wav(short format, short bits, byte[] data)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write(format); w.Write((short)1); w.Write(8000); w.Write(8000 * bits / 8); w.Write((short)(bits / 8)); w.Write(bits);
            w.Write("data"u8); w.Write(data.Length); w.Write(data);
            return ms.ToArray();
        }
        var a = AudioFormats.ReadWav(Wav(1, 24, new byte[] { 0x00, 0x34, 0x12 }), "Test");
        Assert.Equal(new byte[] { 0x34, 0x12 }, a.Pcm);
        var f = AudioFormats.ReadWav(Wav(3, 32, BitConverter.GetBytes(-1f)), "Test");
        Assert.Equal(-32767, BitConverter.ToInt16(f.Pcm));
        Assert.Throws<InvalidOperationException>(() => AudioFormats.ReadWav("RIFF\0\0\0\0WAVEjunk"u8.ToArray(), "Test"));
    }
}
