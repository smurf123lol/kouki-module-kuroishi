using System.Text.Json;
using Kouki.Kuroishi.Web;

namespace Kouki.Kuroishi.Tests;

public sealed class KuroishiModuleTests
{
    [Fact]
    public void Identity_and_manifest_match()
    {
        var module = new KuroishiModule();

        Assert.Equal("kuroishi", module.Id);
        Assert.Equal(5, module.McpTools.Count);
        Assert.DoesNotContain(module.McpTools, t => t.Name == "kouki_add_task");
        Assert.Equal(6, module.Hooks.Count);
        Assert.All(module.Hooks, h =>
        {
            Assert.Equal("kuroishi", h.Owner);
            Assert.StartsWith("kuroishi.", h.Name, StringComparison.Ordinal);
        });

        string manifestPath = Path.Combine(AppContext.BaseDirectory, "module.json");
        Assert.True(File.Exists(manifestPath), "module.json должен копироваться рядом со сборкой.");

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        Assert.Equal("kuroishi", doc.RootElement.GetProperty("id").GetString());
        Assert.Equal(typeof(KuroishiModule).FullName, doc.RootElement.GetProperty("entryType").GetString());
    }
}
