using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

public class SoundTests
{
    [Theory]
    [InlineData("https://example.org/test.wav", "10")]
    [InlineData(@"\\server\music\test.wav", "10")]
    [InlineData(@"C:\audio\{message}.wav", "10")]
    [InlineData(@"C:\audio\ok.wav", "101")]
    [InlineData("test.wav", "50")]
    public void RejectsUnsafeSettings(string path, string volume)
    {
        Assert.NotEmpty(StepRegistry.CreateDefault().Validate([new Step { Kind = "sound.play",
            Args = { ["path"] = path, ["volume"] = volume } }]));
    }

    [Fact]
    public async Task SimulationIsSilentAndLiveWaitsBeforeStop()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav");
        var started = new TaskCompletionSource();
        var finish = new TaskCompletionSource();
        var stopped = false;
        host.Sound.Execute = (path, volume, wait, token) =>
        {
            if (path == null) { stopped = true; return Task.CompletedTask; }
            Assert.Equal(file, path);
            Assert.Equal(35, volume);
            Assert.True(wait);
            started.SetResult();
            return finish.Task.WaitAsync(token);
        };
        host.Runtime.Load([new Recipe { Id = "audio", Steps = [
            new() { Kind = "sound.play", Args = { ["path"] = file, ["volume"] = "35", ["wait"] = "true" } },
            new() { Kind = "sound.stop" }] }]);
        Assert.True((await host.Runtime.RunAsync("audio", simulated: true)).Success);
        Assert.False(stopped || started.Task.IsCompleted);
        Assert.False((await host.Runtime.RunAsync("audio")).Success);
        using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.DeleteOnClose);
        var run = host.Runtime.RunAsync("audio");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(stopped);
        finish.SetResult();
        Assert.True((await run).Success);
        Assert.True(stopped);
    }
}
