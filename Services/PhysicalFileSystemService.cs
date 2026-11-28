using DocumentBarcodeScanner.Abstractions;

namespace DocumentBarcodeScanner.Services;

public sealed class PhysicalFileSystemService : IFileSystemService
{
    public IEnumerable<string> EnumerateFiles(string folder, bool recurse = false) =>
        Directory.EnumerateFiles(folder, "*.*",
            recurse ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);

    public bool FileExists(string path) => File.Exists(path);
    public void EnsureDirectory(string path) => Directory.CreateDirectory(path);
    public void Move(string source, string destination) => File.Move(source, destination, overwrite: false);
    public void Copy(string source, string destination) => File.Copy(source, destination, overwrite: false);
    public void Delete(string path) => File.Delete(path);
    public string GetFileNameWithoutExtension(string path) => Path.GetFileNameWithoutExtension(path);
    public string GetExtension(string path) => Path.GetExtension(path);
    public string GetDirectoryName(string path) => Path.GetDirectoryName(path) ?? string.Empty;
    public string Combine(params string[] parts) => Path.Combine(parts);
}