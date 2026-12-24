using System.Linq;
using System.Text.Json;
using CatModManager.PluginSdk;
using CmmPlugin.NexusMods;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

public class CollectionFomodChoicesTests
{
    private const string Published = """
        {
          "type": "fomod",
          "options": [
            { "name": "Body", "groups": [
              { "name": "Shape", "choices": [ { "name": "Slim", "idx": 1 } ] }
            ] },
            { "name": "Hair", "groups": [] }
          ]
        }
        """;

    [Fact]
    public void TheChoicesOfAPublishedManifestAreRead()
    {
        var choices = JsonSerializer.Deserialize<NexusCollectionFomodChoices>(Published);

        var preset = NexusCollectionResolver.ToFomodPreset(choices)!;

        Assert.Equal(["Body", "Hair"], preset.Steps.Select(s => s.Name));
        var group = preset.Steps[0].Groups.Single();
        Assert.Equal("Shape", group.Name);
        Assert.Equal([new FomodPresetOption(1, "Slim")], group.Options);
    }
}
