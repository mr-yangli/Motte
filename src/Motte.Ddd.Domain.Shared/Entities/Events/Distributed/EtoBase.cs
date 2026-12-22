namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Base type for entity event transfer objects carrying optional transport metadata.</summary>
[Serializable]
public abstract class EtoBase
{
    /// <summary>Creates an ETO with an empty metadata bag.</summary>
    protected EtoBase()
    {
        Properties = new Dictionary<string, string>();
    }

    /// <summary>Gets or sets transport metadata associated with the transfer object.</summary>
    public Dictionary<string, string> Properties { get; set; }
}
