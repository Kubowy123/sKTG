using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using sKTG.Core.Models;

namespace sKTG.Core.Storage;

/// <summary>
/// Persists profiles (one JSON file per profile) and app settings in %APPDATA%\sKTG.
/// All writes are atomic (temp file + replace) so a crash cannot leave a half-written profile.
/// </summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public string DataDirectory { get; }
    public string ProfilesDirectory { get; }
    public string SettingsPath { get; }
    public int LastSkippedProfileCount { get; private set; }
    public string? LastWarning { get; private set; }

    public ProfileStore(string? dataDirectory = null)
    {
        DataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "sKTG")
            : dataDirectory;
        ProfilesDirectory = Path.Combine(DataDirectory, "profiles");
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ProfilesDirectory);
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            if (settings.SchemaVersion < AppSettings.CurrentSchemaVersion)
                settings.AutoUpdateCheck = false; // migration: automatic updates are opt-in from schema 2
            settings.Normalize();
            return settings;
        }
        catch
        {
            TryBackupCorruptFile(SettingsPath);
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();
        WriteAllTextAtomic(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>
    /// Loads every profile. If none exists, <paramref name="createDefaultIfEmpty"/> is used to create one
    /// and save it. Damaged files are moved to a "corrupt" folder and skipped.
    /// </summary>
    public List<Profile> LoadProfiles(Func<Profile> createDefaultIfEmpty)
    {
        ArgumentNullException.ThrowIfNull(createDefaultIfEmpty);
        LastSkippedProfileCount = 0;
        LastWarning = null;

        var profiles = new List<Profile>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = Directory.Exists(ProfilesDirectory)
            ? Directory.GetFiles(ProfilesDirectory, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();

        foreach (var file in files)
        {
            try
            {
                var json = File.ReadAllText(file, Encoding.UTF8);
                var profile = JsonSerializer.Deserialize<Profile>(json, JsonOptions);
                if (profile is null)
                {
                    SkipCorrupt(file);
                    continue;
                }
                profile.Normalize();

                var stem = Path.GetFileNameWithoutExtension(file);
                if (!IsValidId(profile.Id) || ids.Contains(profile.Id))
                {
                    if (IsValidId(stem) && !ids.Contains(stem))
                    {
                        profile.Id = stem;
                    }
                    else
                    {
                        string newId;
                        do { newId = Guid.NewGuid().ToString("N"); } while (ids.Contains(newId));
                        profile.Id = newId;
                    }
                }
                ids.Add(profile.Id);
                profiles.Add(profile);
            }
            catch
            {
                SkipCorrupt(file);
            }
        }

        if (profiles.Count == 0)
        {
            var profile = createDefaultIfEmpty() ?? Profile.CreateDefault("Default");
            profile.Normalize();
            EnsureValidUniqueId(profile, ids);
            SaveProfile(profile);
            profiles.Add(profile);
        }

        return profiles
            .OrderBy(p => p.CreatedUtc)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public void SaveProfile(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Normalize();
        if (!IsValidId(profile.Id)) profile.Id = Guid.NewGuid().ToString("N");
        profile.UpdatedUtc = DateTime.UtcNow;
        Directory.CreateDirectory(ProfilesDirectory);
        string path = Path.Combine(ProfilesDirectory, profile.Id + ".json");
        WriteAllTextAtomic(path, JsonSerializer.Serialize(profile, JsonOptions));
    }

    public void DeleteProfile(string id)
    {
        if (!IsValidId(id)) return;
        string path = Path.Combine(ProfilesDirectory, id + ".json");
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignored - a failed delete should not crash the app
        }
    }

    public string GetProfilePath(string id) => Path.Combine(ProfilesDirectory, id + ".json");

    private void SkipCorrupt(string file)
    {
        LastSkippedProfileCount++;
        TryBackupCorruptFile(file);
    }

    private void TryBackupCorruptFile(string path)
    {
        try
        {
            var dir = Path.Combine(DataDirectory, "corrupt");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(path)}-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(path)}");
            File.Move(path, target, overwrite: true);
        }
        catch
        {
            // ignored
        }
    }

    private static bool IsValidId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= 64 && id.All(c => char.IsLetterOrDigit(c) || c is '-' or '_');

    private static void EnsureValidUniqueId(Profile profile, HashSet<string> ids)
    {
        if (!IsValidId(profile.Id) || ids.Contains(profile.Id))
        {
            string newId;
            do { newId = Guid.NewGuid().ToString("N"); } while (ids.Contains(newId));
            profile.Id = newId;
        }
        ids.Add(profile.Id);
    }

    private static void WriteAllTextAtomic(string path, string content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllText(tmp, content, Utf8NoBom);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignored */ }
        }
    }
}
