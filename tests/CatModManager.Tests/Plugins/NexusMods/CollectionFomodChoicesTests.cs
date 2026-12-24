using System.Linq;
using System.Text.Json;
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
            ] }
          ]
        }
        """;

    [Fact]
    public void TheChoicesOfAPublishedManifestAreRead()
    {
        var choices = JsonSerializer.Deserialize<NexusCollectionFomodChoices>(Published);

        var group = NexusCollectionResolver.ToFomodPreset(choices)!.Groups.Single();

        Assert.Equal("Shape", group.GroupName);
        Assert.Equal(["Slim"], group.SelectedNames);
        Assert.Equal([1], group.SelectedIndices);
    }
}
