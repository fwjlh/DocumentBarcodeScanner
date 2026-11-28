namespace DocumentBarcodeScanner.Abstractions;

public interface IFileSystemService
{
    IEnumerable<string> EnumerateFiles(string folder, bool recurse = false);
    bool FileExists(string path);
    void EnsureDirectory(string path);
    void Move(string source, string destination);
    void Copy(string source, string destination);
    void Delete(string path);
    string GetFileNameWithoutExtension(string path);
    string GetExtension(string path);
    string GetDirectoryName(string path);
    string Combine(params string[] parts);
}