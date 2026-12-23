namespace DssHarness.Core.Platform;

/// <summary>
/// What <c>NetShareGetInfo</c> answers at level 2 of a share this machine serves, read as its documentation says: success,
/// with the folder the share holds in <c>SHARE_INFO_2.shi2_path</c>; <c>NERR_NetNameNotFound</c> where no share has that
/// name; <c>ERROR_ACCESS_DENIED</c> where "the user does not have access to the requested information" - which an account
/// logged on to this machine has, and any other only as a member of the Administrators, Power Users, Print Operators or
/// Server Operators group ("NetShareGetInfo function", Return value and Remarks). The one reader of that answer, which a
/// test reads on every system.
/// </summary>
internal static class SharedFolderAnswer
{
    /// <summary>NERR_Success.</summary>
    public const int Success = 0;

    /// <summary>ERROR_ACCESS_DENIED.</summary>
    public const int AccessDenied = 5;

    /// <summary>NERR_NetNameNotFound: the share name does not exist.</summary>
    public const int NoSuchShare = 2310;

    /// <summary>
    /// The folder <paramref name="status"/> and <paramref name="folder"/> say the share <paramref name="share"/> holds, or why
    /// that cannot be told, naming the share: none of that name, this account not let read it - with what lets one - a share
    /// that holds no folder, or another error, by its number.
    /// </summary>
    /// <param name="share">The share's name, as it was asked.</param>
    /// <param name="status">What the call answered.</param>
    /// <param name="folder">The folder it stored, where it answered success.</param>
    public static WindowsTold Of(string share, int status, string? folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(share);

        return status switch
        {
            Success when !string.IsNullOrEmpty(folder) => WindowsTold.Of(folder),
            Success => WindowsTold.Not($"the share '{share}' holds no folder of this machine"),
            NoSuchShare => WindowsTold.Not($"this machine serves no share named '{share}'"),
            AccessDenied => WindowsTold.Not(
                $"this account may not read which folder the share '{share}' holds - Windows tells it to an account logged on to this "
                + "machine, and to any other only as a member of its Administrators, Power Users, Print Operators or Server Operators group"),
            _ => WindowsTold.Not($"which folder the share '{share}' holds could not be read (error {status})"),
        };
    }
}
