namespace MulticlassRace.Services.Teams;

public interface ITeamLogoStorage
{
    /// <summary>
    /// Validates and stores a team logo, replacing any earlier logo for the team.
    /// Returns the public URL of the stored file.
    /// </summary>
    /// <exception cref="InvalidLogoException">The file is too large or not an accepted image type.</exception>
    Task<string> SaveAsync(Guid teamId, string originalFileName, string contentType, long length, Func<Stream> openRead);

    /// <summary>
    /// Every distinct logo uploaded so far, newest first. Identical pictures stored under several
    /// teams are listed once.
    /// </summary>
    Task<IReadOnlyList<string>> ListUploadedAsync();

    /// <summary>Whether the picture behind a logo URL is still in the logo folder.</summary>
    bool Exists(string logoUrl);

    /// <summary>
    /// Gives the team a copy of an already uploaded logo, so the same picture never has to be uploaded
    /// again. The copy is the team's own file, so replacing it later never touches another team.
    /// Returns the public URL of the team's logo.
    /// </summary>
    /// <exception cref="InvalidLogoException">The logo no longer exists.</exception>
    Task<string> UseUploadedAsync(Guid teamId, string logoUrl);

    /// <summary>The full path of every stored logo, for a backup.</summary>
    IReadOnlyList<string> ListFiles();

    /// <summary>
    /// Puts a logo from a backup back under its own name, replacing the current one. Returns false, and stores
    /// nothing, when the name or size is not that of a logo.
    /// </summary>
    Task<bool> RestoreAsync(string fileName, byte[] content);
}

public sealed class InvalidLogoException : Exception
{
    public InvalidLogoException(string message) : base(message)
    {
    }
}
