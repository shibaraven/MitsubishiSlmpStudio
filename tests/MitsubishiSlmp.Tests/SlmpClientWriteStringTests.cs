using System;
using System.Linq;
using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class SlmpClientWriteStringTests
{
    [TestMethod]
    public void WriteString_DefaultLengthWritesNullTerminatedPayload()
    {
        using var server = new BinarySlmpCaptureServer();
        var client = new SlmpClient("127.0.0.1", server.Port);
        Assert.IsTrue(client.Connect());

        client.WriteString("D100", "ABCD");
        byte[] request = server.WaitForRequest();

        AssertWriteCommandForD100(request, expectedWordCount: 3);
        CollectionAssert.AreEqual(
            new byte[] { 0x41, 0x42, 0x43, 0x44, 0x00, 0x00 },
            request.Skip(21).ToArray());
    }

    [TestMethod]
    public void WriteString_FixedLengthClearsUnusedBytesAndKeepsTerminator()
    {
        using var server = new BinarySlmpCaptureServer();
        var client = new SlmpClient("127.0.0.1", server.Port);
        Assert.IsTrue(client.Connect());

        client.WriteString("D100", "ABCDEFG", wordCount: 3);
        byte[] request = server.WaitForRequest();

        AssertWriteCommandForD100(request, expectedWordCount: 3);
        CollectionAssert.AreEqual(
            new byte[] { 0x41, 0x42, 0x43, 0x44, 0x45, 0x00 },
            request.Skip(21).ToArray());
    }

    private static void AssertWriteCommandForD100(byte[] request, int expectedWordCount)
    {
        Assert.AreEqual(0x50, request[0]);
        Assert.AreEqual(0x00, request[1]);
        Assert.AreEqual(0x1401, ReadUInt16(request, 11));
        Assert.AreEqual(0x0000, ReadUInt16(request, 13));
        Assert.AreEqual(100, request[15] | (request[16] << 8) | (request[17] << 16));
        Assert.AreEqual(0xA8, request[18]);
        Assert.AreEqual(expectedWordCount, ReadUInt16(request, 19));
        Assert.HasCount(21 + expectedWordCount * 2, request);
    }

    private static int ReadUInt16(byte[] bytes, int offset)
    {
        return bytes[offset] | (bytes[offset + 1] << 8);
    }
}
