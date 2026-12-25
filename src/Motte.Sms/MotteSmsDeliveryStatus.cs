namespace Motte.Sms;

/// <summary>Asynchronous delivery state of one accepted message.</summary>
public enum MotteSmsDeliveryStatus
{
    /// <summary>The provider returned a state this contract does not classify, or the message is not yet traceable.</summary>
    Unknown = 0,

    /// <summary>The provider accepted the message and has no final handset result yet.</summary>
    Pending = 1,

    /// <summary>The provider reports delivery to the handset.</summary>
    Delivered = 2,

    /// <summary>The provider reports that delivery failed.</summary>
    Failed = 3,
}
