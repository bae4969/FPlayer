using FPlayer.Core.Subtitles;
using Xunit;

namespace FPlayer.Tests;

public class LrcParserTests
{
    [Fact]
    public void ParsesMultiTimestampsAndFindsActiveLine()
    {
        const string lrc = """
            [ti:Test Song]
            [00:05.00]첫 번째 소절
            [00:10.50][00:30.00]후렴구 가사
            [00:20.00]두 번째 소절
            """;

        var lines = LrcParser.ParseText(lrc);
        Assert.Equal(4, lines.Count);
        Assert.Equal("첫 번째 소절", lines[0].Text);
        Assert.Equal("후렴구 가사", lines[1].Text);
        Assert.Equal("두 번째 소절", lines[2].Text);
        Assert.Equal("후렴구 가사", lines[3].Text);

        Assert.Equal(-1, LrcParser.FindActiveLineIndex(lines, 1.0));
        Assert.Equal(0, LrcParser.FindActiveLineIndex(lines, 6.0));
        Assert.Equal(1, LrcParser.FindActiveLineIndex(lines, 15.0));
        Assert.Equal(3, LrcParser.FindActiveLineIndex(lines, 32.0));
    }
}
