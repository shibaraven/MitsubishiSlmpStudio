using System.Linq;
using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class BlockPlannerTests
{
    [TestMethod]
    public void Plan_MergesNearbyTagsAndSkipsStrings()
    {
        var client = new SlmpClient("127.0.0.1", 1);
        var tags = new[]
        {
            new PlcTag("Speed", "D100", DataType.Int16),
            new PlcTag("Temp", "D104", DataType.Real),
            new PlcTag("Run", "M10", DataType.Bool),
            new PlcTag("Alarm", "M14", DataType.Bool),
            new PlcTag("Batch", "D200", DataType.Str),
        };

        var blocks = BlockPlanner.Plan(tags, client,
            maxGapWord: 4, maxLenWord: 10, maxGapBit: 8, maxLenBit: 20);

        Assert.HasCount(2, blocks);

        var wordBlock = blocks.Single(b => !b.IsBit);
        Assert.AreEqual("D", wordBlock.Device.Name);
        Assert.AreEqual(100, wordBlock.Start);
        Assert.AreEqual(6, wordBlock.Length);
        CollectionAssert.AreEqual(new[] { 0, 4 }, wordBlock.Slots.Select(s => s.Offset).ToArray());
        CollectionAssert.AreEqual(new[] { "Speed", "Temp" }, wordBlock.Slots.Select(s => s.Tag.Name).ToArray());

        var bitBlock = blocks.Single(b => b.IsBit);
        Assert.AreEqual("M", bitBlock.Device.Name);
        Assert.AreEqual(10, bitBlock.Start);
        Assert.AreEqual(5, bitBlock.Length);
        CollectionAssert.AreEqual(new[] { 0, 4 }, bitBlock.Slots.Select(s => s.Offset).ToArray());
    }

    [TestMethod]
    public void Plan_WordBackedBoolSharesWordBlocks()
    {
        var client = new SlmpClient("127.0.0.1", 1);
        var tags = new[]
        {
            new PlcTag("WordFlag", "D100.3", DataType.Bool),
            new PlcTag("WordValueFlag", "D101", DataType.Bool),
            new PlcTag("Word", "D102", DataType.Int16),
        };

        var blocks = BlockPlanner.Plan(tags, client,
            maxGapWord: 2, maxLenWord: 10, maxGapBit: 8, maxLenBit: 20);

        Assert.HasCount(1, blocks);
        var block = blocks[0];
        Assert.IsFalse(block.IsBit);
        Assert.AreEqual(100, block.Start);
        Assert.AreEqual(3, block.Length);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, block.Slots.Select(s => s.Offset).ToArray());
        CollectionAssert.AreEqual(new[] { 3, -1, -1 }, block.Slots.Select(s => s.BitIndex).ToArray());
    }
}
