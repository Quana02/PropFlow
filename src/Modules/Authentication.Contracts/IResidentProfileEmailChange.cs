using System;
using System.Threading;
using System.Threading.Tasks;

namespace PropFlow.Modules.Authentication.Contracts;

// Authentication owns verification; Residents persists its own profile inside
// the account transaction without exposing entities or DbContexts.
public interface IResidentProfileEmailChange
{
    Task<bool> UpdateFromProfileAsync(Guid managerId, Guid residentId, string newEmail,
        bool identityCheckedInPerson, Func<string?, CancellationToken, Task> saveProfile,
        CancellationToken ct);
}
