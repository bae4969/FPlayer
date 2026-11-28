using System.Text;
using FPlayer.Core.Subtitles;
using Xunit;

namespace FPlayer.Tests;

public class SmiToAssConverterTests
{
    static SmiToAssConverterTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [Fact]
    public void ConvertsKoreanSmiWithNbspClearAndHtmlStyles()
    {
        const string smi = """
            <SAMI>
            <HEAD>
            <STYLE TYPE="text/css">
            .KRCC { Name: 한국어; lang: ko-KR; }
            .ENCC { Name: English; lang: en-US; }
            </STYLE>
            </HEAD>
            <BODY>
            <SYNC Start=1000><P Class=KRCC>안녕하세요<br><font color="#FFFF00">노란색 <i>기울임</i></font>
            <SYNC Start=1000><P Class=ENCC>Hello &amp; Welcome
            <SYNC Start=3500><P Class=KRCC>&nbsp;
            <SYNC Start=4000><P Class=ENCC>&nbsp;
            <SYNC Start=5000><P Class=KRCC><b>굵은 글씨</b>
            </BODY>
            </SAMI>
            """;

        var tracks = SmiToAssConverter.ConvertText(smi);

        Assert.Equal(2, tracks.Count);
        // Korean track sorted first
        Assert.Equal("KRCC", tracks[0].LanguageClass);
        Assert.Equal("한국어", tracks[0].DisplayName);
        Assert.Equal(2, tracks[0].EventCount);
        Assert.Contains(@"Dialogue: 0,0:00:01.00,0:00:03.50,Default,,0,0,0,,안녕하세요\N{\c&H00FFFF&}노란색 {\i1}기울임{\i0}{\c}", tracks[0].AssContent);
        Assert.Contains(@"Dialogue: 0,0:00:05.00,0:00:10.00,Default,,0,0,0,,{\b1}굵은 글씨{\b0}", tracks[0].AssContent);

        Assert.Equal("ENCC", tracks[1].LanguageClass);
        Assert.Equal("English", tracks[1].DisplayName);
        Assert.Equal(1, tracks[1].EventCount);
        Assert.Contains("Hello & Welcome", tracks[1].AssContent);
    }

    [Fact]
    public void AutoDetectsCp949Encoding()
    {
        const string sample = "<SAMI><BODY><SYNC Start=500><P Class=KRCC>한글 CP949 테스트<SYNC Start=2500><P Class=KRCC>&nbsp;</BODY></SAMI>";
        var cp949Bytes = Encoding.GetEncoding(949).GetBytes(sample);

        var decoded = SmiToAssConverter.DecodeBytes(cp949Bytes, "auto");
        Assert.Contains("한글 CP949 테스트", decoded);

        var tracks = SmiToAssConverter.ConvertText(decoded);
        Assert.Single(tracks);
        Assert.Contains("한글 CP949 테스트", tracks[0].AssContent);
    }

    [Fact]
    public void HandlesNamedHtmlColorsAndSkipsEmptySyncBlocks()
    {
        const string smi = """
            <SAMI><BODY>
            <SYNC Start=0><P>&nbsp;
            <SYNC Start=2000><P><font color="skyblue">하늘색</font>
            <SYNC Start=4000><P>   &nbsp;
            </BODY></SAMI>
            """;

        var tracks = SmiToAssConverter.ConvertText(smi);
        Assert.Single(tracks);
        Assert.Equal(1, tracks[0].EventCount);
        Assert.Contains(@"{\c&HEBCE87&}하늘색{\c}", tracks[0].AssContent);
    }
}
