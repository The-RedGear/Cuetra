using Cuetra.Core.Points;
using Cuetra.Core.Storage;
using System.Security.Cryptography;
using System.Text;

namespace Cuetra.Core.Viewers;

public sealed record ViewerProfile(string Notes, Dictionary<string, string> Fields)
{
    static string Location(UserDataPaths paths, ViewerKey key)
    {
        var identity = $"{key.Platform.Length}:{key.Platform}{key.UserId}";
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(paths.Root, "ViewerProfiles", id + ".json");
    }

    public static ViewerProfile Load(UserDataPaths paths, ViewerKey key)
    {
        var path = Location(paths, key);
        if (!File.Exists(path)) return new("", new());
        var data = AtomicFile.ReadJson<ViewerProfile>(path);
        if (data?.Notes == null || data.Fields == null) throw new InvalidDataException();
        return data;
    }

    public void Save(UserDataPaths paths, ViewerKey key) => AtomicFile.WriteJson(Location(paths, key), this);
}
