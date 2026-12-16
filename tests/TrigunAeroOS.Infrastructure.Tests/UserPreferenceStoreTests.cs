using TrigunAeroOS.Infrastructure.FileStorage;

namespace TrigunAeroOS.Infrastructure.Tests;

public sealed class UserPreferenceStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("trigun-prefs-").FullName;

    [Fact]
    public void A_value_survives_a_new_store_over_the_same_folder()
    {
        var paths = new AppDataPaths(_root, "Data/app.db");
        Assert.True(new UserPreferenceStore(paths, "pilot").Write("Theme", "Light"));

        Assert.Equal("Light", new UserPreferenceStore(paths, "pilot").Read("Theme"));
        Assert.Null(new UserPreferenceStore(paths, "pilot").Read("Other"));
    }

    [Fact]
    public void Each_windows_user_has_their_own_file_inside_the_data_root()
    {
        var paths = new AppDataPaths(_root, "Data/app.db");
        new UserPreferenceStore(paths, "alice").Write("Theme", "Light");

        Assert.Null(new UserPreferenceStore(paths, "bob").Read("Theme"));
        var file = new UserPreferenceStore(paths, @"..\..\evil").FilePath;
        Assert.StartsWith(Path.Combine(paths.Root, "Settings", "Preferences"), file, StringComparison.Ordinal);
        Assert.DoesNotContain("..", Path.GetFileName(file), StringComparison.Ordinal);
    }

    [Fact]
    public void A_damaged_file_reads_as_empty_and_is_replaced_on_the_next_write()
    {
        var paths = new AppDataPaths(_root, "Data/app.db");
        var store = new UserPreferenceStore(paths, "pilot");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "{ not json");

        Assert.Null(store.Read("Theme"));
        Assert.True(store.Write("Theme", "Dark"));
        Assert.Equal("Dark", new UserPreferenceStore(paths, "pilot").Read("Theme"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
