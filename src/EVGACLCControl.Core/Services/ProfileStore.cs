using System.Text.Json;
using System.Text.Json.Serialization;
using EVGACLCControl.Core.Models;

namespace EVGACLCControl.Core.Services;

public sealed class ProfileStore(string directory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Replace,
        Converters = { new CurvePresetConverter(), new JsonStringEnumConverter() }
    };

    private readonly string path = Path.Combine(directory, "profiles.json");

    private sealed class CurvePresetConverter : JsonConverter<CurvePreset>
    {
        public override CurvePreset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType switch
            {
                JsonTokenType.String when Enum.TryParse<CurvePreset>(reader.GetString(), true, out var preset) => preset,
                JsonTokenType.Number when reader.TryGetInt32(out int value) => (CurvePreset)value,
                _ => throw new JsonException("Unrecognized fan curve preset.")
            };

        // Older versions understand custom curves and preserve all six points.
        public override void Write(Utf8JsonWriter writer, CurvePreset value, JsonSerializerOptions options) =>
            writer.WriteStringValue((value == CurvePreset.Gaming ? CurvePreset.Custom : value).ToString());
    }

    public async Task<(ProfileLibrary Library, string? Warning)> LoadAsync()
    {
        ProfileLibrary library;
        try
        {
            await using var stream = File.OpenRead(path);
            var loaded = await JsonSerializer.DeserializeAsync<ProfileLibrary>(stream, JsonOptions);
            library = loaded?.IsValid() == true
                ? loaded
                : throw new JsonException("Invalid profile settings.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return (ProfileLibrary.CreateDefault(), null);
        }
        catch (JsonException)
        {
            string backup = Path.Combine(directory, $"profiles.invalid-{Guid.NewGuid():N}.json");
            try
            {
                File.Move(path, backup);
                return (ProfileLibrary.CreateDefault(), $"Invalid profile data was moved to {Path.GetFileName(backup)}. Loaded defaults.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new IOException("Unable to preserve the invalid profile file.", error);
            }
        }

        var upgraded = library.AddMissingDefaults();
        if (ReferenceEquals(library, upgraded))
            return (library, null);

        try
        {
            await SaveAsync(upgraded);
            return (upgraded, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (upgraded, $"The default profiles are available in this session. Could not save the upgrade. {error.Message}");
        }
    }

    public async Task SaveAsync(ProfileLibrary library)
    {
        if (!library.IsValid())
            throw new ArgumentException("Invalid profile settings.", nameof(library));

        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".profiles-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, library, JsonOptions);
                await stream.FlushAsync();
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
