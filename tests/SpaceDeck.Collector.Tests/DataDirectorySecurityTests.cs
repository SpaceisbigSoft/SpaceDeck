using System.Security.AccessControl;
using System.Security.Principal;

namespace SpaceDeck.Collector.Tests;

/// <summary>
/// Securing the data folder of the service, on a real folder (Windows only: elsewhere the tests do nothing). A folder of
/// another account can't be made without administrator rights, so what happens to such entries isn't tested here.
/// </summary>
public sealed class DataDirectorySecurityTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("spacedeck-secure-").FullName;
    private readonly string _data;
    private readonly string _outside;
    private readonly List<string> _removed = [];

    public DataDirectorySecurityTests()
    {
        _data = Path.Combine(_root, "SpaceDeck");
        _outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows() && Directory.Exists(_data))
        {
            // Without administrator rights this account may only read there now: as its owner it can take that back.
            if (new DirectoryInfo(_data).LinkTarget is not null)
            {
                Directory.Delete(_data);
            }
            else
            {
                var inherited = new DirectorySecurity();
                inherited.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                new DirectoryInfo(_data).SetAccessControl(inherited);
            }
        }

        Directory.Delete(_root, recursive: true);
    }

    private static List<(string Account, FileSystemRights Rights, bool Allowed)> Rules(FileSystemSecurity security) =>
        [.. security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(r => (r.IdentityReference.Value, r.FileSystemRights, r.AccessControlType == AccessControlType.Allow))
            .OrderBy(r => r.Value, StringComparer.Ordinal)];

    private static readonly (string, FileSystemRights, bool)[] OnlyTheServiceWrites =
    [
        ("S-1-5-18", FileSystemRights.FullControl, true), // SYSTEM
        ("S-1-5-32-544", FileSystemRights.FullControl, true), // Administrators
        ("S-1-5-32-545", FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, true), // Users
    ];

    [Fact]
    public void ANewFolder_IsMade_WhereOnlyTheServiceWrites()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Null(DataDirectorySecurity.Secure(_data, _removed));

        var security = new DirectoryInfo(_data).GetAccessControl();
        Assert.True(security.AreAccessRulesProtected); // nothing comes from ProgramData, where everyone may make files
        Assert.Equal(OnlyTheServiceWrites, Rules(security));
        Assert.Empty(_removed);
    }

    [Fact]
    public void AnOpenFolder_IsClosed_WithEverythingInIt_AndItsFilesStay()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var history = Directory.CreateDirectory(Path.Combine(_data, "history")).FullName;
        var file = Path.Combine(history, "raw.sdh");
        File.WriteAllText(file, "readings");
        var open = new DirectoryInfo(_data).GetAccessControl();
        open.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(_data).SetAccessControl(open);

        Assert.Null(DataDirectorySecurity.Secure(_data, _removed));
        Assert.Null(DataDirectorySecurity.Secure(_data, _removed)); // and again at every start

        Assert.Equal(OnlyTheServiceWrites, Rules(new DirectoryInfo(_data).GetAccessControl()));
        Assert.Equal(OnlyTheServiceWrites, Rules(new DirectoryInfo(history).GetAccessControl()));
        Assert.Equal(OnlyTheServiceWrites, Rules(new FileInfo(file).GetAccessControl()));
        Assert.Equal("readings", File.ReadAllText(file));
        Assert.Empty(_removed);
    }

    [Fact]
    public void LinksInIt_AreTakenAway_AndWhatTheyLeadToStays()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(Path.Combine(_data, "history"));
        var victim = Path.Combine(_outside, "victim.txt");
        File.WriteAllText(victim, "someone else's");
        var before = Rules(new FileInfo(victim).GetAccessControl());
        var logs = Path.Combine(_data, "logs");
        var second = Path.Combine(_data, "history", "raw.sdh");
        if (!Links.TryJunction(logs, _outside) || !Links.TryHardLink(second, victim))
        {
            return; // a file system without links
        }

        Assert.Null(DataDirectorySecurity.Secure(_data, _removed));

        Assert.False(Directory.Exists(logs));
        Assert.False(File.Exists(second));
        Assert.Equal([second, logs], _removed.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal("someone else's", File.ReadAllText(victim));
        Assert.Equal(before, Rules(new FileInfo(victim).GetAccessControl())); // the folder's rules didn't reach it through the link
    }

    [Fact]
    public void ALinkInPlaceOfTheFolder_IsNotUsed_NorFollowed()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var before = Rules(new DirectoryInfo(_outside).GetAccessControl());
        if (!Links.TryJunction(_data, _outside))
        {
            return; // a file system without links
        }

        Assert.Contains("is a link", DataDirectorySecurity.Secure(_data, _removed), StringComparison.Ordinal);

        Assert.True(Directory.Exists(_data));
        Assert.Equal(before, Rules(new DirectoryInfo(_outside).GetAccessControl()));
        Assert.Empty(_removed);
    }

    [Fact]
    public void AFolderThatCantBeMade_IsAReason_NotAnException()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var file = Path.Combine(_outside, "file");
        File.WriteAllText(file, "");

        Assert.Contains("Couldn't secure", DataDirectorySecurity.Secure(Path.Combine(file, "SpaceDeck"), _removed), StringComparison.Ordinal);
    }
}
