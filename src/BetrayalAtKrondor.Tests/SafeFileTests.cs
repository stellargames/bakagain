namespace BetrayalAtKrondor.Tests;

using System;
using System.IO;

using GameData;

using Xunit;

public sealed class SafeFileTests : IDisposable {
    private readonly string _dir = Directory.CreateTempSubdirectory("safefile").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Write_CreatesTheFileAndReplacesAnOldOne() {
        string path = Path.Combine(_dir, "SAVE01.GAM");
        SafeFile.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        SafeFile.WriteAllBytes(path, new byte[] { 4, 5 });
        Assert.Equal(new byte[] { 4, 5 }, File.ReadAllBytes(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(_dir));
    }

    [Fact]
    public void AWriteThatFails_LeavesTheOldFileWhole() {
        string path = Path.Combine(_dir, "SAVE01.GAM");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        Directory.CreateDirectory(path + ".tmp"); // the temp file cannot be created: the write fails part-way
        Assert.ThrowsAny<Exception>(() => SafeFile.WriteAllBytes(path, new byte[] { 9 }));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
    }

    [Fact]
    public void WriteAllText_IsUtf8WithoutAByteOrderMark() {
        string path = Path.Combine(_dir, "mods.json");
        SafeFile.WriteAllText(path, "é");
        Assert.Equal(new byte[] { 0xC3, 0xA9 }, File.ReadAllBytes(path));
    }
}
