using System.Text;
using FrameWise.Games;
using FrameWise.Optimization;

namespace FrameWise.Tests;

public class ConfigTests
{
    private const string Blk = "graphicsQuality:t=\"movie\"\r\n\r\nvideo{\r\n  vsync:b=yes\r\n  resolution:t=\"2560 x 1440\"\r\n  mode:t=\"fullscreenwindowed\"\r\n  fpsLimit:i=0\r\n  antialiasing_mode:t=\"dlss\"\r\n  antialiasing_upscaling:t=\"quality\"\r\n}\r\n\r\ngraphics{\r\n  shadowQuality:t=\"ultrahigh\"\r\n  enableBVH:b=yes\r\n  texquality:t=\"high\"\r\n}\r\n";
    private const string Ini = "[/Script/FortniteGame.FortGameUserSettings]\r\nbUseVSync=False\r\nResolutionSizeX=2560\r\nResolutionSizeY=1440\r\nFrameRateLimit=144.000000\r\nFullscreenMode=1\r\n\r\n[ScalabilityGroups]\r\nsg.ResolutionQuality=100\r\nsg.ShadowQuality=3\r\nsg.GlobalIlluminationQuality=4\r\n";
    private const string Valve = "\"video.cfg\"\n{\n\t\"setting.defaultres\"\t\t\"1920\"\n\t\"setting.defaultresheight\"\t\t\"1440\"\n\t\"setting.mat_vsync\"\t\t\"1\"\n\t\"setting.msaa_samples\"\t\t\"4\"\n\t\"setting.videocfg_fsr_detail\"\t\t\"2\"\n}\n";
    private const string Xml = "<Settings>\n  <graphics>\n    <MSAA value=\"4\" />\n    <ReflectionMSAA value=\"8\" />\n    <GrassQuality value=\"3\" />\n  </graphics>\n  <video>\n    <ScreenWidth value=\"1920\" />\n    <ScreenHeight value=\"1080\" />\n    <VSync value=\"1\" />\n  </video>\n</Settings>";

    private static ConfigDefinition Definition(string id) => ConfigDefinitions.All.First(d => d.Id == id);

    [Fact]
    public void Reads_war_thunder()
    {
        var config = GraphicsReader.Parse(Definition("warthunder"), Blk, null);
        Assert.Equal((2560, 1440), (config.Width, config.Height));
        Assert.True(config.VSync);
        Assert.True(config.RayTracing);
        Assert.Null(config.FpsCap);
        Assert.Equal(0.667, config.RenderScale);
        Assert.Equal("high", config.Items.Single(i => i.Label == "Shadows").LowerRaw);
    }

    [Fact]
    public void Reads_unreal_and_treats_cinematic_as_maximum()
    {
        var config = GraphicsReader.Parse(Definition("unreal"), Ini, null);
        Assert.Equal(144, config.FpsCap);
        Assert.False(config.VSync);
        Assert.Equal(1, config.Quality);
        Assert.Equal("3", config.Items.Single(i => i.Label == "Global illumination").LowerRaw);
    }

    [Fact]
    public void Reads_source2_and_xml()
    {
        var cs = GraphicsReader.Parse(Definition("cs2"), Valve, null);
        Assert.Equal((1920, 1440), (cs.Width, cs.Height));
        Assert.Equal("FSR Quality", cs.Upscaler);
        var gta = GraphicsReader.Parse(Definition("gtav"), Xml, null);
        Assert.Equal("4×", gta.Items.Single(i => i.Label == "MSAA anti-aliasing").Display);
        Assert.Equal("8×", gta.Items.Single(i => i.Label == "Reflection MSAA").Display);
    }

    [Theory]
    [InlineData("warthunder", Blk, "graphics", "shadowQuality", "high", "shadowQuality:t=\"ultrahigh\"", "shadowQuality:t=\"high\"")]
    [InlineData("warthunder", Blk, "video", "vsync", "no", "vsync:b=yes", "vsync:b=no")]
    [InlineData("unreal", Ini, "ScalabilityGroups", "sg.ShadowQuality", "2", "sg.ShadowQuality=3", "sg.ShadowQuality=2")]
    [InlineData("cs2", Valve, null, "setting.msaa_samples", "2", "\"setting.msaa_samples\"\t\t\"4\"", "\"setting.msaa_samples\"\t\t\"2\"")]
    [InlineData("gtav", Xml, "MSAA", "value", "2", "<MSAA value=\"4\" />", "<MSAA value=\"2\" />")]
    public void Edit_changes_only_one_value(string id, string text, string? section, string key, string value, string before, string after)
    {
        var document = new ConfigDocument(Definition(id).Format, text);
        Assert.True(document.Set(section, key, value));
        Assert.Equal(text.Replace(before, after), document.Text);
    }

    [Theory]
    [InlineData("2\r\nInjected=1")]
    [InlineData("2\" evil=\"1")]
    public void Rejects_values_that_break_the_file(string value)
    {
        var document = new ConfigDocument(ConfigFormat.Ini, Ini);
        Assert.False(document.Set("ScalabilityGroups", "sg.ShadowQuality", value));
        Assert.Equal(Ini, document.Text);
    }

    [Theory]
    [InlineData("utf-8", false)]
    [InlineData("utf-8", true)]
    [InlineData("utf-16", true)]
    public void Write_keeps_encoding_and_makes_backup(string name, bool bom)
    {
        var encoding = name == "utf-16" ? Encoding.Unicode : new UTF8Encoding(bom);
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, Ini + "Gracz=Łukasz\r\n", encoding);
            var original = File.ReadAllBytes(file);
            var previous = ActionCatalog.WriteSetting(Definition("unreal"), file, "ScalabilityGroups", "sg.ShadowQuality", "1", out var backup);
            Assert.Equal("3", previous);
            Assert.Equal(original, File.ReadAllBytes(backup));
            ActionCatalog.WriteSetting(Definition("unreal"), file, "ScalabilityGroups", "sg.ShadowQuality", "3", out var second);
            Assert.Equal(original, File.ReadAllBytes(file));
            File.Delete(backup);
            File.Delete(second);
        }
        finally { File.Delete(file); }
    }
}
