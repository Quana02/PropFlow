namespace PropFlow.Modules.Residents.Domain.ResidentApartments;

/// <summary>The apartment-specific relationship condition shared by registration and private apartment notices.</summary>
public static class ResidentAccountRelationshipRule
{
    public static bool Allows(bool isCurrentOwner, bool apartmentHasCurrentOwner, bool isActiveTenantHead) =>
        isCurrentOwner || !apartmentHasCurrentOwner && isActiveTenantHead;
}
