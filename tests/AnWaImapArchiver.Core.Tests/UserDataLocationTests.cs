using AnWaImapArchiver.Core.Services;

namespace AnWaImapArchiver.Core.Tests;

/// <summary>The environment variable is process-wide; these tests do not run in parallel with others.</summary>
[CollectionDefinition(nameof(EnvironmentCollection), DisableParallelization = true)]
public sealed class EnvironmentCollection;

[Collection(nameof(EnvironmentCollection))]
public sealed class UserDataLocationTests
{
    [Fact]
    public void Default_is_the_local_application_data_folder()
    {
        string? previous = Environment.GetEnvironmentVariable(UserDataLocation.OverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(UserDataLocation.OverrideVariable, null);

            Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnWa-IMAP-Archiver"), new UserDataLocation().DirectoryPath);
        }
        finally
        {
            Environment.SetEnvironmentVariable(UserDataLocation.OverrideVariable, previous);
        }
    }

    [Fact]
    public void Environment_variable_replaces_the_folder_for_test_runs()
    {
        string? previous = Environment.GetEnvironmentVariable(UserDataLocation.OverrideVariable);
        string folder = Path.Combine(Path.GetTempPath(), "AnWaImapArchiver.Tests", "data");
        try
        {
            Environment.SetEnvironmentVariable(UserDataLocation.OverrideVariable, folder);

            Assert.Equal(Path.GetFullPath(folder), new UserDataLocation().DirectoryPath);
        }
        finally
        {
            Environment.SetEnvironmentVariable(UserDataLocation.OverrideVariable, previous);
        }
    }
}
