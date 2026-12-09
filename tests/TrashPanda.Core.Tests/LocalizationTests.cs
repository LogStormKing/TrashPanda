using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using TrashPanda.Core.Localization;

namespace TrashPanda.Core.Tests;

[Collection("Global state")]
public class LocalizationTests
{
    [Fact]
    public void English_translates_known_keys_and_falls_back_for_unknown()
    {
        try
        {
            Loc.Init("en");
            Assert.Equal("Home", Loc.T("Ana sayfa"));
            Assert.Equal("3 files", Loc.F("{0} dosya", 3));
            Assert.Equal("çevrilmemiş metin", Loc.T("çevrilmemiş metin"));
        }
        finally
        {
            Loc.Init("tr");
        }
        Assert.Equal("Ana sayfa", Loc.T("Ana sayfa"));
    }

    [Fact]
    public void Translations_keep_every_placeholder()
    {
        using var s = typeof(Loc).Assembly.GetManifestResourceStream("TrashPanda.Core.Localization.en.json")!;
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
        Assert.True(map.Count > 700);

        static string[] Holes(string t) => Regex.Matches(t, @"\{\d+(?:[:,][^}]*)?\}").Select(m => m.Value).Order().ToArray();
        var broken = map.Where(kv => !Holes(kv.Key).SequenceEqual(Holes(kv.Value))).Select(kv => kv.Key).ToList();
        Assert.Empty(broken);
    }
}
