namespace WinPack.Core.Exceptions;

public sealed class EntityNotFoundException : WinPackException
{
    public EntityNotFoundException(string entityName, string key)
        : base($"{entityName} '{key}' was not found.")
    {
        EntityName = entityName;
        Key = key;
    }

    public string EntityName { get; }

    public string Key { get; }
}
