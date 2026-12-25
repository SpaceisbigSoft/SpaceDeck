using SpaceDeck.Core.Remote;

namespace SpaceDeck.Core.Tests;

public class QrCodeTests
{
    /// <summary>What <see cref="QrCode"/> drew when an independent reader (ZXing) read this address from it, and 500 other texts.</summary>
    private static readonly string[] Address =
    [
        "#######.#.#.##..#.#######",
        "#.....#.##....#...#.....#",
        "#.###.#.#....#....#.###.#",
        "#.###.#..#..#####.#.###.#",
        "#.###.#.##..#.....#.###.#",
        "#.....#..#........#.....#",
        "#######.#.#.#.#.#.#######",
        "..........##.##..........",
        "#..######.##...#.#..#.###",
        "##..##.#...###.###..####.",
        "..#.#.##.##..###.#####..#",
        ".##..#......#..#.#..#####",
        "...#.##.......#.###.....#",
        "#......###..#..#...##..#.",
        "####..##.#...#.###...####",
        "#..##....##.#.#.#...#.#.#",
        "#.#...#...#####.#####.##.",
        "........####..###...#..#.",
        "#######.#.#.###.#.#.##..#",
        "#.....#.##.#.#..#...#...#",
        "#.###.#.#.###..#######...",
        "#.###.#.###.##....##.#.##",
        "#.###.#..###..#.....#.###",
        "#.....#...#....#.####.###",
        "#######.#..#..###.#..#..#",
    ];

    [Fact]
    public void AnAddress_IsDrawnAsAReaderReadIt()
    {
        var code = QrCode.Of("http://192.168.1.20:8187")!;
        Assert.Equal(Address, Enumerable.Range(0, code.Size).Select(y => string.Concat(Enumerable.Range(0, code.Size).Select(x => code[x, y] ? '#' : '.'))));
    }

    [Theory]
    [InlineData(1, 21)]
    [InlineData(14, 21)]
    [InlineData(15, 25)]
    [InlineData(26, 25)]
    [InlineData(27, 29)]
    [InlineData(QrCode.MaxBytes, 29)]
    public void ItsSize_FollowsTheText(int length, int size) => Assert.Equal(size, QrCode.Of(new string('x', length))!.Size);

    [Fact]
    public void TheLongestAddress_Fits() => Assert.NotNull(QrCode.Of("http://255.255.255.255:65535"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0123456789012345678901234567890123456789012")] // 43
    [InlineData("ääääääääääääääääääääää")] // 22 letters, 44 bytes
    public void WhatDoesntFit_GivesNone(string? text) => Assert.Null(QrCode.Of(text));
}
