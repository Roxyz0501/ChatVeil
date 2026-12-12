using System.Globalization;
using System.Text.Json;

namespace ChatVeil;

internal sealed class Configuration
{
    public int Version { get; set; } = 1;
    public string? Language { get; set; }
    public bool Enabled { get; set; } = true;
    public bool AutoShow { get; set; }
    public int FontSize { get; set; } = 16;
}

// Only these small preferences are persisted. Chat content never reaches the store.
internal sealed class ConfigurationStore : IDisposable
{
    private enum State { Missing, Damaged, Unsupported, Valid }
    private const int Interval = 60_000;
    private readonly object gate = new();
    private readonly string path;
    private readonly Action<string, Exception?>? report;
    private readonly Action? beforeCommit;
    private readonly Func<long> clock;
    private long nextCheck;
    private byte[]? saved;
    private int failures;
    private bool dirty, writing, disposed, loadFailed;

    public bool IsReadOnly => loadFailed || Notice == "ConfigUnsupported";
    public Configuration Value { get; private set; } = new();
    public string Notice { get; private set; } = "";
    internal int Attempts { get; private set; }
    internal int Writes { get; private set; }
    internal long LogicalBytes { get; private set; }

    public ConfigurationStore(string path, Action<string, Exception?>? report = null,
        Func<long>? clock = null, Action? beforeCommit = null)
    {
        this.path = Path.GetFullPath(path);
        this.report = report;
        this.clock = clock ?? (() => Environment.TickCount64);
        this.beforeCommit = beforeCommit;
        nextCheck = this.clock() + Interval;
        Load();
    }

    private static State Read(string file, out Configuration value)
    {
        value = new();
        try
        {
            using var input = File.OpenRead(file);
            if (input.Length > 16 * 1024) return State.Damaged;
            using var doc = JsonDocument.Parse(input, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var json = doc.RootElement;
            int version = json.GetProperty("Version").GetInt32();
            if (version > 1) return State.Unsupported;
            int size = json.GetProperty("FontSize").GetInt32();
            if (version != 1 || size is < 12 or > 32) return State.Damaged;
            value = new Configuration
            {
                Language = json.TryGetProperty("Language", out var lang) && lang.ValueKind == JsonValueKind.String
                    ? lang.GetString() : null,
                Enabled = json.GetProperty("Enabled").GetBoolean(),
                AutoShow = json.GetProperty("AutoShow").GetBoolean(),
                FontSize = size,
            };
            return State.Valid;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return State.Missing; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        { return State.Damaged; }
    }

    private string[] Backups()
    {
        try
        {
            var prefix = path + ".bak.";
            return Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(prefix) + "*")
                .Where(f => f.Length == prefix.Length + 19 && long.TryParse(f.AsSpan(prefix.Length),
                    NumberStyles.None, CultureInfo.InvariantCulture, out _))
                .OrderDescending(StringComparer.Ordinal).ToArray();
        }
        catch (DirectoryNotFoundException) { return []; }
    }

    private void Load()
    {
        try
        {
            var state = Read(path, out var value);
            if (state == State.Unsupported) { Notify("ConfigUnsupported"); return; }
            if (state == State.Valid)
            {
                Value = value;
                saved = JsonSerializer.SerializeToUtf8Bytes(value);
                return;
            }
            foreach (var backup in Backups())
            {
                if (Read(backup, out value) != State.Valid) continue;
                Value = value;
                dirty = true;
                Notify("ConfigRecovered");
                Flush();
                return;
            }
            if (state == State.Damaged) Notify("ConfigDamaged");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file in use is not evidence of corruption. Never replace it with defaults.
            loadFailed = true;
            Notify("ConfigSaveStopped", ex);
        }
    }

    private void Notify(string key, Exception? ex = null)
    {
        Notice = key;
        report?.Invoke(key, ex);
    }

    public void Edit(Action<Configuration> edit)
    {
        lock (gate)
        {
            if (disposed || loadFailed || Notice == "ConfigUnsupported") return;
            edit(Value);
            Value.FontSize = Math.Clamp(Value.FontSize, 12, 32);
            dirty = true;
        }
    }

    public void Tick()
    {
        lock (gate)
        {
            var now = clock();
            if (disposed || now < nextCheck) return;
            nextCheck = now + Interval;
            Flush();
        }
    }

    public void Retry()
    {
        lock (gate)
        {
            if (disposed || Notice == "ConfigUnsupported") return;
            failures = 0;
            if (loadFailed)
            {
                loadFailed = false;
                Notice = "";
                Load();
            }
            else Flush();
        }
    }

    public void Flush()
    {
        lock (gate)
        {
            if (disposed || writing || !dirty || failures >= 3 || Notice == "ConfigUnsupported") return;
            var snapshot = JsonSerializer.SerializeToUtf8Bytes(Value);
            dirty = false; // An edit during commit sets this again for the next check.
            if (!snapshot.AsSpan().SequenceEqual(saved))
            {
                writing = true;
                try
                {
                    Attempts++;
                    Commit(snapshot);
                    saved = snapshot;
                    Writes++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    dirty = true;
                    failures++;
                    if (failures == 1) Notify("ConfigSaveFailed", ex);
                    if (failures == 3) Notify("ConfigSaveStopped", ex);
                    return;
                }
                finally { writing = false; }
            }
            failures = 0;
            if (Notice is "ConfigSaveFailed" or "ConfigSaveStopped") Notice = "";
        }
    }

    private void Commit(byte[] snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(snapshot);
                LogicalBytes += snapshot.Length;
                output.Flush(true);
            }
            beforeCommit?.Invoke();
            if (Read(temp, out var staged) != State.Valid ||
                !snapshot.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(staged)))
                throw new IOException("Configuration verification failed.");

            var current = Read(path, out _);
            if (current == State.Missing) File.Move(temp, path);
            else if (current == State.Damaged)
                File.Replace(temp, path, path + ".corrupt." + Guid.NewGuid().ToString("N"));
            else if (current == State.Unsupported) throw new IOException("Newer configuration found.");
            else
            {
                // Advance the sequence even if the wall clock went backwards.
                var backups = Backups();
                var last = backups.Length == 0 ? 0 : long.Parse(backups[0].AsSpan(path.Length + 5), CultureInfo.InvariantCulture);
                var id = Math.Max(DateTime.UtcNow.Ticks, last + 1).ToString("D19", CultureInfo.InvariantCulture);
                File.Replace(temp, path, path + ".bak." + id);
                int retained = 1;
                foreach (var file in backups)
                {
                    try { if (Read(file, out _) == State.Valid && ++retained > 3) File.Delete(file); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Retry on next commit. */ }
                }
            }
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            Flush();
            disposed = true;
        }
    }
}
