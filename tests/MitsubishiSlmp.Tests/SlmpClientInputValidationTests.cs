using System.Collections.Generic;
using System.Linq;
using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class SlmpClientInputValidationTests
{
    [TestMethod]
    public void RandomRead_RejectsBitDevicesAndTooManyAddressesBeforeNetworkUse()
    {
        var client = new SlmpClient("127.0.0.1", 1);

        var bitDevice = AssertEx.Throws<SlmpException>(
            () => client.RandomRead(new[] { "M0" }, new string[0]));
        var tooMany = AssertEx.Throws<SlmpException>(
            () => client.RandomRead(Enumerable.Range(0, 256).Select(i => "D" + i).ToArray(), new string[0]));

        StringAssert.Contains(bitDevice.Message, "字元件");
        StringAssert.Contains(tooMany.Message, "255");
    }

    [TestMethod]
    public void RandomWrite_RejectsBitDevicesAndTooManyAddressesBeforeNetworkUse()
    {
        var client = new SlmpClient("127.0.0.1", 1);

        var bitDevice = AssertEx.Throws<SlmpException>(
            () => client.RandomWrite(new[] { new KeyValuePair<string, short>("M0", 1) }, null));
        var tooMany = AssertEx.Throws<SlmpException>(
            () => client.RandomWrite(Enumerable.Range(0, 256)
                .Select(i => new KeyValuePair<string, short>("D" + i, (short)i)), null));

        StringAssert.Contains(bitDevice.Message, "字元件");
        StringAssert.Contains(tooMany.Message, "255");
    }

    [TestMethod]
    public void SendRawHex_RejectsMalformedInputBeforeNetworkUse()
    {
        var client = new SlmpClient("127.0.0.1", 1);

        var oddLength = AssertEx.Throws<SlmpException>(() => client.SendRawHex("ABC", 1));
        var badCharacter = AssertEx.Throws<SlmpException>(() => client.SendRawHex("50 GG", 1));
        var empty = AssertEx.Throws<SlmpException>(() => client.SendRawHex(" - \t ", 1));

        StringAssert.Contains(oddLength.Message, "偶數");
        StringAssert.Contains(badCharacter.Message, "非法字元");
        StringAssert.Contains(empty.Message, "不可為空");
    }

    [TestMethod]
    public void ArrayOperations_RejectInvalidCountsBeforeNetworkUse()
    {
        var client = new SlmpClient("127.0.0.1", 1);

        AssertEx.Throws<SlmpException>(() => client.ReadInt16Array("D0", 0));
        AssertEx.Throws<SlmpException>(() => client.ReadRealArray("D0", 32768));
        AssertEx.Throws<SlmpException>(() => client.WriteBoolArray("M0", new bool[0]));
        AssertEx.Throws<SlmpException>(() => client.ReadString("D0", 0));
    }
}
