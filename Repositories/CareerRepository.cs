using Microsoft.EntityFrameworkCore;
using MulticlassRace.Data;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;

namespace MulticlassRace.Repositories;

public class CareerRepository : ICareerRepository
{
    private readonly AppDbContext _context;

    public CareerRepository(AppDbContext context)
    {
        _context = context;
    }

    // Untracked, so a page that stays open sees a result the import worker saved in the meantime.
    public async Task<IReadOnlyList<Career>> GetAllAsync()
        => await _context.Careers.AsNoTracking().OrderByDescending(c => c.UpdatedUtc).ToListAsync();

    public Task<Career?> GetAsync(Guid careerId)
        => _context.Careers.AsNoTracking().FirstOrDefaultAsync(c => c.CareerId == careerId);

    public async Task SaveStateJsonAsync(Guid careerId, string stateJson, IReadOnlyCollection<Achievement>? trophies = null)
    {
        var career = await _context.Careers.FirstOrDefaultAsync(c => c.CareerId == careerId);

        if (career is null)
        {
            career = new Career { CareerId = careerId };
            _context.Careers.Add(career);
        }

        career.StateJson = stateJson;
        career.UpdatedUtc = DateTime.UtcNow;

        _context.Achievements.AddRange(trophies ?? []);

        await _context.SaveChangesAsync();

        // The tracked copy would hide another context's later save from the change detection above.
        _context.Entry(career).State = EntityState.Detached;
    }

    public Task DeleteAsync(Guid careerId) => _context.Careers.Where(c => c.CareerId == careerId).ExecuteDeleteAsync();
}
