namespace DssHarness.Core;

/// <summary>
/// Every implementation of the contract <typeparamref name="T"/> the core holds, found by one scan of the core and, for a
/// contract of the codebase graph's, its parts (<see cref="CoreParts.For"/>): what the
/// composition root registers, and what a registry of this build is made from where no container is asked - so an
/// implementation is registered by being written. The one scan of every contract the core is open to: the codebase
/// graph's languages, the web search's kinds. It is the core's own, at its root, rather than the composition root's: a
/// registry below the application layer reads it, and nothing below that layer reaches into the composition root.
/// </summary>
/// <typeparam name="T">The contract.</typeparam>
public static class CoreImplementations<T>
    where T : class
{
    private static IReadOnlyList<T>? _ofThisBuild;

    /// <summary>
    /// Every concrete type of the core and its parts that implements <typeparamref name="T"/>, by its full name - but one nested
    /// private to another type, which no code outside its holder can name: its holder's own, made by it alone, never written
    /// to be registered.
    /// </summary>
    public static IReadOnlyList<Type> Types { get; } =
        [.. CoreParts.For(typeof(T)).SelectMany(part => part.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false, IsNestedPrivate: false } && typeof(T).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)];

    /// <summary>One of each for the whole process, made with no argument: for what has no container to ask - help.</summary>
    public static IReadOnlyList<T> OfThisBuild => LazyInitializer.EnsureInitialized(ref _ofThisBuild, Made);

    /// <summary>
    /// One of each, made anew with no argument: what a container's registry of them holds, asked for as the registry is and not as
    /// the services are registered, for the scan of a contract of the codebase graph's loads every part of the core, which most commands never use.
    /// </summary>
    public static IReadOnlyList<T> Made() => [.. Types.Select(type => (T)Activator.CreateInstance(type)!)];
}
