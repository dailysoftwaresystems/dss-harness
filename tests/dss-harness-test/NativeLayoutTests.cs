using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DssHarness.Tests;

/// <summary>
/// Each structure laid out by hand for a system's own call, held to where the system's header puts each of its members. Two members
/// of one size that stand in each other's place read well and say something else: a job's peak of memory was its largest process's.
/// </summary>
public sealed partial class NativeLayoutTests
{
    /// <summary>
    /// Each structure on a 64-bit system, as its header lays it out - the member's name here at its offset there - and its size: by
    /// the file that declares it, for more than one keeps a structure of its own by one name.
    /// </summary>
    private static readonly Dictionary<string, (int Size, string Members)> Headers = new(StringComparer.Ordinal)
    {
        // clang-c/Index.h, CXString.h and CXSourceLocation.h: a part this tool reads nothing of may be left off an end.
        ["ClangLibrary.Unsaved"] = (24, "File 0, Text 8, Length 16"),
        ["ClangLibrary.NativeText"] = (16, "_data 0, _flags 8"),
        ["ClangLibrary.Cursor"] = (32, "Kind 0, _more 4, _first 8, _second 16, _third 24"),
        ["ClangLibrary.Place"] = (24, "_first 0, _second 8, _at 16"),
        ["ClangLibrary.NativeType"] = (24, "Kind 0, _first 8, _second 16"),
        ["ClangLibrary.IndexPlace"] = (24, "_first 0, _second 8, _at 16"),
        ["ClangLibrary.Indexed"] = (88, "_kind 0, Cursor 8, Place 40, Entity 64, Parent 72, _container 80"),
        ["ClangLibrary.IndexedEntity"] = (64, "_kind 0, _template 4, _language 8, _name 16, _symbol 24, Cursor 32"),
        ["ClangLibrary.PlaceRange"] = (24, "_first 0, _second 8, _begin 16, _end 20"),

        // The runtime's pal_io.h and pal_uid.h, the first in room enough for what follows its inode.
        ["UnixFiles.Status"] = (512, "Flags 0, Mode 4, Owner 8, Group 12, Size 16, AccessTime 24, AccessTimeNanoseconds 32, WriteTime 40, WriteTimeNanoseconds 48, ChangeTime 56, ChangeTimeNanoseconds 64, BirthTime 72, BirthTimeNanoseconds 80, Device 88, SpecialDevice 96, Inode 104"),
        ["UnixFiles.DirectoryEntry"] = (16, "Name 0, NameLength 8, InodeType 12"),
        ["HostPlatform.PasswdEntry"] = (48, "Name 0, Password 8, UserId 16, GroupId 20, UserInfo 24, HomeDirectory 32, Shell 40"),

        // The C library's time.h, signal.h of macOS and poll.h, mach/mach_time.h of macOS, and the kernel's linux/landlock.h.
        ["HostPlatform.Timespec"] = (16, "Seconds 0, Nanoseconds 8"),
        ["Containment.SignalAction"] = (16, "Handler 0, Mask 8, Flags 12"),
        ["PipeBytes.PollFd"] = (8, "Fd 0, Events 4, Revents 6"),
        ["ProcessKernel.MachUnit"] = (8, "Numerator 0, Denominator 4"),
        ["Landlock.RulesetAttributes"] = (24, "HandledAccessFs 0, HandledAccessNet 8, Scoped 16"),

        // Windows: minwinbase.h, winternl.h, ntdef.h.
        ["WindowsHeld.Overlapped"] = (32, "Internal 0, InternalHigh 8, Offset 16, OffsetHigh 20, Event 24"),
        ["WindowsHeld.ObjectAttributes"] = (48, "Length 0, RootDirectory 8, ObjectName 16, Attributes 24, SecurityDescriptor 32, SecurityQualityOfService 40"),
        ["WindowsHeld.UnicodeString"] = (16, "Length 0, MaximumLength 2, Buffer 8"),
        ["WindowsHeld.IoStatusBlock"] = (16, "Status 0, Information 8"),
        ["WindowsPlaces.FindData"] = (592, "Attributes 0, CreatedLow 4, CreatedHigh 8, AccessedLow 12, AccessedHigh 16, WrittenLow 20, WrittenHigh 24, SizeHigh 28, SizeLow 32, Reserved0 36, Reserved1 40, FileName 44, AlternateFileName 564"),
        ["ProcessGoing.ExtendedBasicInformation"] = (64, "Size 0, ExitStatus 8, PebBaseAddress 16, AffinityMask 24, BasePriority 32, UniqueProcessId 40, InheritedFromUniqueProcessId 48, Flags 56"),

        // Windows: psapi.h and lmshare.h.
        ["MemoryGauge.PerformanceInformation"] = (104, "Size 0, CommitTotal 8, CommitLimit 16, CommitPeak 24, PhysicalTotal 32, PhysicalAvailable 40, SystemCache 48, KernelTotal 56, KernelPaged 64, KernelNonpaged 72, PageSize 80, HandleCount 88, ProcessCount 92, ThreadCount 96"),
        ["WindowsPlaces.ShareInfo2"] = (56, "NetName 0, Type 8, Remark 16, Permissions 24, MaxUses 28, CurrentUses 32, Path 40, Password 48"),

        // Windows: processthreadsapi.h and winbase.h, twice, for the two starts of a process.
        ["Containment.StartupInfo"] = (104, Startup),
        ["Containment.ProcessInformation"] = (24, "Process 0, Thread 8, ProcessId 16, ThreadId 20"),
        ["DetachedProcessLauncher.StartupInfo"] = (104, Startup),
        ["DetachedProcessLauncher.StartupInfoEx"] = (112, "StartupInfo 0, AttributeList 104"),
        ["DetachedProcessLauncher.ProcessInformation"] = (24, "Process 0, Thread 8, ProcessId 16, ThreadId 20"),

        // Windows: winnt.h, whose extended limits end on PeakProcessMemoryUsed and then PeakJobMemoryUsed.
        ["Containment.JobObjectBasicLimitInformation"] = (64, "PerProcessUserTimeLimit 0, PerJobUserTimeLimit 8, LimitFlags 16, MinimumWorkingSetSize 24, MaximumWorkingSetSize 32, ActiveProcessLimit 40, Affinity 48, PriorityClass 56, SchedulingClass 60"),
        ["Containment.JobObjectBasicAccountingInformation"] = (48, "TotalUserTime 0, TotalKernelTime 8, ThisPeriodTotalUserTime 16, ThisPeriodTotalKernelTime 24, TotalPageFaultCount 32, TotalProcesses 36, ActiveProcesses 40, TotalTerminatedProcesses 44"),
        ["Containment.JobObjectExtendedLimitInformation"] = (144, "Basic 0, Counted 64, ProcessMemoryLimit 112, JobMemoryLimit 120, ProcessMemoryPeak 128, JobMemoryPeak 136"),
        ["Containment.IoCounters"] = (48, "ReadOperations 0, WriteOperations 8, OtherOperations 16, ReadTransferred 24, WriteTransferred 32, OtherTransferred 40"),
    };

    private const string Startup = "Size 0, Reserved 8, Desktop 16, Title 24, X 32, Y 36, Width 40, Height 44, Columns 48, Rows 52, FillAttribute 56, Flags 60, ShowWindow 64, ReservedSize 66, ReservedBytes 72, StandardInput 80, StandardOutput 88, StandardError 96";

    /// <summary>
    /// Every structure the sources lay out is in the table, and has each member where its header has it. Red where two members are
    /// swapped, one is of another size, or a structure is laid out that nobody held to its header.
    /// </summary>
    [Fact]
    public void EachStructureLaidOutByHand_HasItsMembersWhereItsHeaderHasThem()
    {
        Assert.Equal(8, IntPtr.Size);

        var declared = ArchitectureTests.SourcesUnderSrc()
            .SelectMany(source => LaidOut().Matches(string.Join('\n', source.Lines)).Select(found => $"{Path.GetFileNameWithoutExtension(source.Relative.Split('\\')[^1])}.{found.Groups["name"].Value}"))
            .Order(StringComparer.Ordinal);

        Assert.Equal(Headers.Keys.Order(StringComparer.Ordinal), declared);

        foreach (var (name, header) in Headers)
        {
            var parts = name.Split('.');
            var type = ArchitectureTests.CoreTypes.Single(type => type.Name == parts[1] && Outermost(type).Name == parts[0]);
            var members = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Select(field => (Name: field.Name.TrimStart('<').Split('>')[0], At: (int)Marshal.OffsetOf(type, field.Name)))
                .OrderBy(member => member.At)
                .Select(member => $"{member.Name} {member.At}");

            Assert.Equal((name, header.Size, header.Members), (name, Marshal.SizeOf(type), string.Join(", ", members)));
        }
    }

    private static Type Outermost(Type type) => type.DeclaringType is { } outer ? Outermost(outer) : type;

    [GeneratedRegex(@"\[StructLayout\([^\n]*\)\]\n\s*[a-z ]*struct (?<name>\w+)")]
    private static partial Regex LaidOut();
}
