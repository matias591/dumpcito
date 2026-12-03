using System.Text.Json;
using Dumpcito.Core.Updates;
using Xunit;

namespace Dumpcito.Core.Tests;

public class UpdateSpecTests
{
    static JsonElement Spec()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var p = Path.Combine(d.FullName, "spec", "update-cases.json");
            if (File.Exists(p)) return JsonDocument.Parse(File.ReadAllText(p)).RootElement.Clone();
            d = d.Parent;
        }
        throw new FileNotFoundException("spec/update-cases.json not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void CompareCases()
    {
        foreach (var c in Spec().GetProperty("compare").EnumerateArray())
            Assert.Equal(c[2].GetBoolean(), UpdateFeed.IsNewer(c[0].GetString(), c[1].GetString()));
    }

    [Fact]
    public void Sha256Cases()
    {
        foreach (var c in Spec().GetProperty("sha256").EnumerateArray())
            Assert.Equal(c[1].ValueKind == JsonValueKind.Null ? null : c[1].GetString(), UpdateFeed.ParseSha256(c[0].GetString()));
    }

    [Fact]
    public void ReleaseCases()
    {
        foreach (var c in Spec().GetProperty("releases").EnumerateArray())
        {
            var name = c.GetProperty("name").GetString();
            var rel = UpdateFeed.ParseRelease(c.GetProperty("json").GetRawText());
            var exp = c.GetProperty("expect");
            if (exp.ValueKind == JsonValueKind.Null) { Assert.True(rel == null, name); continue; }
            Assert.NotNull(rel);
            Assert.Equal(exp.GetProperty("version").GetString(), rel!.Version);
            Assert.Equal(exp.GetProperty("assets").EnumerateArray().Select(x => x.GetString()!).Order(), rel.Assets.Keys.Order());
        }
    }
}
