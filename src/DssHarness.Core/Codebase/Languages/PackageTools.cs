namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The tools one package manager's packages are built and tested with, as their documentation says: what they look for
/// by names of their own, written in no manifest, and the programs a manifest's scripts give a file to by an option.
/// </summary>
/// <param name="Beside">What they look for in the package's own directory, as paths from it.</param>
/// <param name="Above">What they look for there and in each directory above it.</param>
/// <param name="Programs">The programs, each by its file's name before its first dot: <c>jest</c> is <c>node_modules/.bin/jest.cmd</c> too.</param>
/// <param name="Compilers">Those of them that build TypeScript projects, each given by its configuration or by its directory.</param>
internal sealed record PackageTools(IReadOnlyList<string> Beside, IReadOnlyList<string> Above, IReadOnlySet<string> Programs, IReadOnlySet<string> Compilers);
