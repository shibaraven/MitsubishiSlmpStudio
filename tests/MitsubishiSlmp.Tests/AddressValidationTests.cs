using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class AddressValidationTests
{
    [TestMethod]
    public void ParseAddress_UsesLongestDeviceNameAndSeriesRadix()
    {
        var fx = new SlmpClient("127.0.0.1", 1, PlcSeries.Fx5u);
        var qr = new SlmpClient("127.0.0.1", 1, PlcSeries.QrL);

        var sm = fx.ParseAddress("SM10", out int smNumber);
        fx.ParseAddress("X10", out int fxXNumber);
        qr.ParseAddress("X10", out int qrXNumber);

        Assert.AreEqual("SM", sm.Name);
        Assert.AreEqual(10, smNumber);
        Assert.AreEqual(8, fxXNumber);
        Assert.AreEqual(16, qrXNumber);
    }

    [TestMethod]
    public void ParseBoolAddress_SupportsBitDevicesWordBitsAndWordValues()
    {
        var client = new SlmpClient("127.0.0.1", 1);

        var bit = client.ParseBoolAddress("M10");
        var wordBit = client.ParseBoolAddress("D100.3");
        var wordValue = client.ParseBoolAddress("D101");

        Assert.IsTrue(bit.IsBitDevice);
        Assert.AreEqual("M", bit.Device.Name);
        Assert.AreEqual(10, bit.Number);

        Assert.IsTrue(wordBit.IsWordBit);
        Assert.AreEqual("D", wordBit.Device.Name);
        Assert.AreEqual(100, wordBit.Number);
        Assert.AreEqual(3, wordBit.BitIndex);

        Assert.IsTrue(wordValue.IsWordValue);
        Assert.AreEqual("D", wordValue.Device.Name);
        Assert.AreEqual(101, wordValue.Number);
    }

    [TestMethod]
    public void ValidateAddressForType_RejectsInvalidDeviceKinds()
    {
        var client = new SlmpClient("127.0.0.1", 1);

        var intOnBit = AssertEx.Throws<SlmpException>(
            () => client.ValidateAddressForType("M0", DataType.Int16, 8));
        var badStringLength = AssertEx.Throws<SlmpException>(
            () => client.ValidateAddressForType("D0", DataType.Str, 0));
        var bitIndexOnBitDevice = AssertEx.Throws<SlmpException>(
            () => client.ValidateAddressForType("M0.1", DataType.Bool, 8));

        StringAssert.Contains(intOnBit.Message, "Int16");
        StringAssert.Contains(badStringLength.Message, "字串字數");
        StringAssert.Contains(bitIndexOnBitDevice.Message, "不可再指定");
    }

    [TestMethod]
    public void DeviceTables_IncludeRetentiveTimerDevicesFromSpec()
    {
        var client = new SlmpClient("127.0.0.1", 1);

        var ss = client.ParseAddress("SS0", out int ssNumber);
        var sc = client.ParseAddress("SC0", out int scNumber);
        var sn = client.ParseAddress("SN0", out int snNumber);

        Assert.AreEqual("SS", ss.Name);
        Assert.AreEqual(0xC7, ss.BinCode);
        Assert.IsTrue(ss.IsBit);
        Assert.AreEqual(0, ssNumber);

        Assert.AreEqual("SC", sc.Name);
        Assert.AreEqual(0xC6, sc.BinCode);
        Assert.IsTrue(sc.IsBit);
        Assert.AreEqual(0, scNumber);

        Assert.AreEqual("SN", sn.Name);
        Assert.AreEqual(0xC8, sn.BinCode);
        Assert.IsFalse(sn.IsBit);
        Assert.AreEqual(0, snNumber);
    }
}
