using System;
using System.IO;
using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class TagStoreTests
{
    [TestMethod]
    public void CsvAndJson_RoundTripTags()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        try
        {
            var tags = new[]
            {
                new PlcTag("Batch,No\"1", "D200", DataType.Str) { StringWords = 12 },
                new PlcTag("Speed", "D100", DataType.Real),
                new PlcTag("Run", "M10", DataType.Bool),
            };

            AssertRoundTrip(Path.Combine(dir, "tags.csv"), tags);
            AssertRoundTrip(Path.Combine(dir, "tags.json"), tags);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void AssertRoundTrip(string path, PlcTag[] tags)
    {
        TagStore.Save(path, tags);
        var loaded = TagStore.Load(path);

        Assert.HasCount(tags.Length, loaded);
        for (int i = 0; i < tags.Length; i++)
        {
            Assert.AreEqual(tags[i].Name, loaded[i].Name);
            Assert.AreEqual(tags[i].Address, loaded[i].Address);
            Assert.AreEqual(tags[i].Type, loaded[i].Type);
            Assert.AreEqual(tags[i].StringWords, loaded[i].StringWords);
        }
    }
}
