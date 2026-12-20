using System.IO;
using System.Runtime.CompilerServices;
using SpaceDeck.App.Services;

// The app's settings folder is one static value for the whole process: test classes that point it at their own folder
// must not run at the same time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SpaceDeck.App.Tests;

internal static class TestSetup
{
    /// <summary>Before any test: a save must never reach the real settings of the PC the tests run on.</summary>
#pragma warning disable CA2255 // meant for applications; a test assembly is loaded by its runner
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void UseOwnFolder() =>
        AppSettings.UseDirectory(Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests"));
}
