using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class PlcProfileTests
{
    [TestMethod]
    public void Fx5uProfile_ValidatesRangeAndWriteSafety()
    {
        var profile = PlcProfileCatalog.Get(PlcSeries.Fx5u);

        profile.ValidateAddress("D7999", DataType.Int16, 8);
        profile.ValidateAddress("D7998", DataType.Real, 8);
        profile.ValidateAddress("X777", DataType.Bool, 8);

        var outOfRange = AssertEx.Throws<SlmpException>(
            () => profile.ValidateAddress("D8000", DataType.Int16, 8));
        var wideOutOfRange = AssertEx.Throws<SlmpException>(
            () => profile.ValidateAddress("D7999", DataType.Real, 8));
        var writeInput = AssertEx.Throws<SlmpException>(
            () => profile.ValidateWriteAddress("X0", DataType.Bool, 8));

        StringAssert.Contains(outOfRange.Message, "超出");
        StringAssert.Contains(wideOutOfRange.Message, "超出");
        StringAssert.Contains(writeInput.Message, "不可寫入");
    }

    [TestMethod]
    public void QrLProfile_UsesHexXYAndLargerZR()
    {
        var profile = PlcProfileCatalog.Get(PlcSeries.QrL);

        profile.ValidateAddress("X10", DataType.Bool, 8);
        profile.ValidateAddress("ZRFFFFF", DataType.Int16, 8);

        var tooLarge = AssertEx.Throws<SlmpException>(
            () => profile.ValidateAddress("ZR100000", DataType.Int16, 8));

        StringAssert.Contains(tooLarge.Message, "超出");
    }
}
