using System.Collections.Generic;
using Fmpostor.Api.Innersloth;
using Fmpostor.Server.WebAdmin;
using Xunit;

namespace Fmpostor.Tests;

public class QqRoomTemplateTests
{
    private static readonly List<QqMessages.RoomLine> Rooms = new()
    {
        new("ABCDEF", 6, 15, "Bob", true, GameStates.NotStarted, null, MapTypes.Polus, 2),
        new("GHIJKL", 10, 15, "Al*ce", false, GameStates.Started, "hello", MapTypes.Skeld, 3),
    };

    [Fact]
    public void PlaceholdersAreRawValues()
    {
        var text = QqMessages.RenderRooms("markdown", "{rooms}", true, "S", Rooms,
            "{code}|{players}|{max}|{state}|{public}|{map}|{impostors}");

        Assert.Equal("ABCDEF|6|15|等待中|公开|波鲁斯|2\nGHIJKL|10|15|游戏中|私密|骷髅舰|3", text);
    }

    [Fact]
    public void RemarkLinesAreDroppedWhenRoomHasNoRemark()
    {
        var text = QqMessages.RenderRooms("plain", "{rooms}", true, "S", Rooms, "{code}\n备注 {remark}");

        Assert.Equal("ABCDEF\nGHIJKL\n备注 hello", text);
    }

    [Fact]
    public void PlayerTextIsEscapedInMarkdownOnly()
    {
        Assert.Contains("Al＊ce", QqMessages.RenderRooms("markdown", "{rooms}", true, "S", Rooms, "{host}"));
        Assert.Contains("Al*ce", QqMessages.RenderRooms("plain", "{rooms}", true, "S", Rooms, "{host}"));
    }

    [Fact]
    public void EmptyRoomListUsesEmptyText()
    {
        var text = QqMessages.RenderRooms("markdown", "{count}:{rooms}", true, "S", new List<QqMessages.RoomLine>(), null, "none");

        Assert.Equal("0:none", text);
    }

    [Fact]
    public void OldEmojiDefaultsFollowTheNewDefault()
    {
        Assert.True(QqMessages.IsDefaultTemplate("## 📡 {server} · 房间报告\n\n{summary}\n\n{rooms}", true));
        Assert.True(QqMessages.IsDefaultTemplate(QqMessages.DefaultStatusReplyTemplate("plain"), false));
        Assert.True(QqMessages.IsDefaultRoomLineTemplate(QqMessages.DefaultRoomLineTemplate("markdown")));
        Assert.False(QqMessages.IsDefaultTemplate("## {server}\n{rooms}", true));
    }
}
