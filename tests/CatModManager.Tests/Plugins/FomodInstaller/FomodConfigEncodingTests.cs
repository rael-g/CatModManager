using System.IO;
using System.Linq;
using System.Text;
using CmmPlugin.FomodInstaller.Parser;
using Xunit;

namespace CatModManager.Tests.Plugins.FomodInstaller;

/// <summary>
/// A ModuleConfig.xml is written by whoever packed the mod, with a text editor nobody chose and a
/// zip tool nobody checked. Reading the bytes the way the declaration says to fails on a good share
/// of the real corpus — always as "invalid character 0x00", always taking the whole install down
/// over bytes that carry no meaning.
/// </summary>
public class FomodConfigEncodingTests
{
    private const string Xml =
        "<config><moduleName>Experience</moduleName></config>";

    private static string NameIn(System.Collections.Generic.IEnumerable<byte> bytes) =>
        (string)FomodParser.LoadConfig(new MemoryStream(bytes.ToArray())).Root!.Element("moduleName")!;

    [Fact]
    public void PlainUtf8IsRead()
    {
        Assert.Equal("Experience", NameIn(Encoding.UTF8.GetBytes(Xml)));
    }

    [Fact]
    public void AByteOrderMarkIsNotContent()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF };
        Assert.Equal("Experience", NameIn([.. bytes, .. Encoding.UTF8.GetBytes(Xml)]));
    }

    [Fact]
    public void Utf16WithAMarkIsRead()
    {
        Assert.Equal("Experience", NameIn(Encoding.Unicode.GetPreamble().Concat(
            Encoding.Unicode.GetBytes(Xml))));
    }

    [Fact]
    public void Utf16BigEndianWithAMarkIsRead()
    {
        Assert.Equal("Experience", NameIn(Encoding.BigEndianUnicode.GetPreamble().Concat(
            Encoding.BigEndianUnicode.GetBytes(Xml))));
    }

    /// <summary>
    /// The shape that has no mark to go by: every other byte a NUL, which no UTF-8 text has. Read as
    /// UTF-8 it dies on the first one.
    /// </summary>
    [Fact]
    public void Utf16WithNoMarkIsReadFromItsShape()
    {
        Assert.Equal("Experience", NameIn(Encoding.Unicode.GetBytes(Xml)));
    }

    /// <summary>
    /// The one that was actually reported: an ASCII declaration on line 1, and the body that follows
    /// it in UTF-16. "hexadecimal value 0x00, is an invalid character. Line 2, position 1."
    /// </summary>
    [Fact]
    public void ADeclarationThatLiesAboutTheBodyDoesNotStopTheInstall()
    {
        var bytes = Encoding.ASCII.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n")
            .Concat(Encoding.Unicode.GetBytes(Xml));

        Assert.Equal("Experience", NameIn(bytes));
    }

    /// <summary>Padding a packer added at the end, which no reader should treat as markup.</summary>
    [Fact]
    public void TrailingPaddingIsNotMarkup()
    {
        Assert.Equal("Experience", NameIn([.. Encoding.UTF8.GetBytes(Xml), 0, 0, 0, 0]));
    }

    /// <summary>
    /// Only what XML cannot hold is dropped. A tab, a newline and an accented name are content, and
    /// a mod named in Portuguese must not come out of here mangled.
    /// </summary>
    [Fact]
    public void RealContentSurvivesTheCleanup()
    {
        var xml = "<config>\n\t<moduleName>Experiência</moduleName>\n</config>";

        Assert.Equal("Experiência", NameIn(Encoding.UTF8.GetBytes(xml)));
    }

    /// <summary>
    /// Nothing here repairs markup. A config with a missing tag is a broken config, and saying so is
    /// more use than guessing what the author meant.
    /// </summary>
    [Fact]
    public void BrokenMarkupStillFails()
    {
        Assert.ThrowsAny<System.Exception>(
            () => NameIn(Encoding.UTF8.GetBytes("<config><moduleName>Experience</config>")));
    }
}
