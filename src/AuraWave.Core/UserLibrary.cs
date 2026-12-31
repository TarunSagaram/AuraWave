namespace AuraWave.Core;

/// <summary>Everything the user made, one file each in one folder. A file that can't be read is left alone and skipped.</summary>
public sealed class UserLibrary
{
    public const int MaxItems = 500;

    private readonly string _folder;
    private readonly List<UserFile> _items = [];

    public UserLibrary(string folder)
    {
        _folder = folder;
        if (!Directory.Exists(folder)) return;
        foreach (string path in Directory.EnumerateFiles(folder, "*" + UserFile.Extension).Take(MaxItems))
        {
            try
            {
                var item = Read(path);
                if (Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id)) _items.Add(item with { Id = id });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { Skipped++; }
        }
    }

    /// <summary>Files in the folder that couldn't be read.</summary>
    public int Skipped { get; }

    public IReadOnlyList<UserFile> Items => _items;

    /// <summary>Adds the item, or replaces the one with the same id. The old file survives if writing fails.</summary>
    public void Save(UserFile item)
    {
        int at = _items.FindIndex(i => i.Id == item.Id);
        if (at < 0 && _items.Count >= MaxItems) throw new IOException($"There is room for {MaxItems} saved items.");
        Write(PathOf(item.Id), item);
        if (at < 0) _items.Add(item);
        else _items[at] = item;
    }

    public void Delete(Guid id)
    {
        File.Delete(PathOf(id));
        _items.RemoveAll(i => i.Id == id);
    }

    /// <summary>Copies a file from anywhere into the library, under a new id. Throws <see cref="FormatException"/> if it isn't valid.</summary>
    public UserFile Import(string path)
    {
        var item = Read(path);
        Save(item);
        return item;
    }

    public static void Export(UserFile item, string path) => Write(path, item);

    /// <summary>A name that isn't taken yet: "Rain", "Rain 2", "Rain 3".</summary>
    public string FreeName(string wanted)
    {
        string name = wanted;
        // A copy of "Rain 2" becomes "Rain 3", not "Rain 2 2".
        string root = System.Text.RegularExpressions.Regex.Replace(wanted, @" [0-9]{1,3}$", "");
        for (int i = 2; _items.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); i++)
            name = UserFile.CleanText(root, UserFile.MaxName - 4) + " " + i;
        return name;
    }

    /// <summary>Unsaved work from the Create screen, kept for next time. Null clears it.</summary>
    public void KeepDraft(UserFile? draft)
    {
        if (draft is null) { if (File.Exists(DraftPath)) File.Delete(DraftPath); }
        else Write(DraftPath, draft);
    }

    public UserFile? LoadDraft()
    {
        try { return File.Exists(DraftPath) ? Read(DraftPath) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    private string DraftPath => Path.Combine(_folder, "unsaved.draft");
    private string PathOf(Guid id) => Path.Combine(_folder, id.ToString("N") + UserFile.Extension);

    private static UserFile Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > UserFile.MaxBytes) throw new FormatException("This file is too large to be an AuraWave file.");
        var bytes = new byte[UserFile.MaxBytes + 1];
        int read = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (read > UserFile.MaxBytes) throw new FormatException("This file is too large to be an AuraWave file.");
        using var text = new StreamReader(new MemoryStream(bytes, 0, read));
        return UserFile.FromJson(text.ReadToEnd());
    }

    private static void Write(string path, UserFile item)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string part = path + ".part";
        File.WriteAllText(part, item.ToJson());
        File.Move(part, path, overwrite: true);
    }
}
