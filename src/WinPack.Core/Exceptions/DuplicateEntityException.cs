namespace WinPack.Core.Exceptions;

public sealed class DuplicateEntityException : WinPackException
{
    public DuplicateEntityException(string entityName, string key)
        : base($"{entityName} '{key}' already exists.")
    {
        EntityName = entityName;
        Key = key;
    }

    public string EntityName { get; }

    public string Key { get; }
}
