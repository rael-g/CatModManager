using System.Linq;
using System.Text.Json;
using CmmPlugin.NexusMods;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

/// <summary>
/// The payload here is what api.nexusmods.com/v2/graphql answered for Appearance Menu Mod
/// (Cyberpunk 2077), trimmed to the fields asked for.
/// </summary>
public class NexusModPageInfoTests
{
    private const string Payload = """
    {
      "data": {
        "mods": {
          "nodes": [
            {
              "modId": 790,
              "name": "Appearance Menu Mod",
              "author": "MaximiliumM",
              "summary": "Ultimate Photo Mode Helper. Spawn Companions. Change Appearances.",
              "pictureUrl": "https://staticdelivery.nexusmods.com/mods/3333/images/790/790-1631509103-891012991.png",
              "modRequirements": {
                "nexusRequirements": {
                  "nodes": [
                    { "modId": "7780", "modName": "Codeware", "externalRequirement": false, "url": "", "notes": "" },
                    { "modId": "107", "modName": "Cyber Engine Tweaks", "externalRequirement": false, "url": "", "notes": "1.2.9+" }
                  ]
                }
              }
            }
          ]
        }
      }
    }
    """;

    private static NexusModPageNode Node() =>
        JsonSerializer.Deserialize<NexusModPageResponse>(Payload)!.Data!.Mods!.Nodes.Single();

    [Fact]
    public void ReadsWhatThePageSaysAboutTheMod()
    {
        var node = Node();

        Assert.Equal("MaximiliumM", node.Author);
        Assert.EndsWith("790-1631509103-891012991.png", node.PictureUrl);
        Assert.StartsWith("Ultimate Photo Mode Helper.", node.Summary);
    }

    /// <summary>
    /// A requirement's mod id arrives quoted, unlike the mod's own. Typed as an int it deserializes
    /// as zero and every requirement points at nothing.
    /// </summary>
    [Fact]
    public void ARequirementsModIdIsAStringOnTheWire()
    {
        var requirements = Node().ModRequirements!.NexusRequirements!.Nodes;

        Assert.Equal(["7780", "107"], requirements.Select(r => r.ModId));
        Assert.Equal(790, Node().ModId);
    }

    [Fact]
    public void KeepsTheAuthorsNoteAsWritten()
    {
        var requirements = Node().ModRequirements!.NexusRequirements!.Nodes;

        Assert.Equal("1.2.9+", requirements.Single(r => r.ModName == "Cyber Engine Tweaks").Notes);
    }
}
