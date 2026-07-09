using System;

namespace MitsubishiSlmp.Tests;

internal static class AssertEx
{
    public static T Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            Assert.Fail(string.Format("Expected exception of type {0}, but got {1}: {2}",
                typeof(T).FullName, ex.GetType().FullName, ex.Message));
        }

        Assert.Fail(string.Format("Expected exception of type {0}, but no exception was thrown.",
            typeof(T).FullName));
        throw new InvalidOperationException();
    }
}
