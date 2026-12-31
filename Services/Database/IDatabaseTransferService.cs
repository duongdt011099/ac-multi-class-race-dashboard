namespace MulticlassRace.Services.Database;

public interface IDatabaseTransferService
{
    /// <summary>Writes a copy of the whole database, careers and uploaded logos included, into <paramref name="folder"/> and returns the file's path.</summary>
    Task<string> ExportAsync(string folder);

    /// <summary>
    /// Replaces every row in the current database with the contents of <paramref name="filePath"/>, and restores the
    /// logos in it.
    /// A copy of the data being replaced is saved first; its path is returned.
    /// </summary>
    Task<string> ImportAsync(string filePath);
}
