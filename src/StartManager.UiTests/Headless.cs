using System.Diagnostics;
using System.Reflection;
using Avalonia.Threading;

namespace StartManager.UiTests;

internal static class Headless
{
    public static void Pump(Func<bool> done, int timeoutMs = 15000)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            Dispatcher.UIThread.RunJobs();
            if (watch.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException("headless condition was not reached in " + timeoutMs + " ms");
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    public static T Field<T>(object target, string name)
    {
        var field = target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(target.GetType().FullName, name);
        return (T)field.GetValue(target)!;
    }

    public static void SetField(object target, string name, object? value)
    {
        var field = target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(target.GetType().FullName, name);
        field.SetValue(target, value);
    }
}
