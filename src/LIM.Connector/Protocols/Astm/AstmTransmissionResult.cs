namespace LIM.Connector.Protocols.Astm;

public enum AstmTransmissionStatus { Completed, Busy, Interrupted, Failed, Cancelled }

/// <summary>Confirmed records are physical acknowledgements, not proof of persistence by the receiving LIS.</summary>
public sealed record AstmTransmissionResult(AstmTransmissionStatus Status, int ConfirmedRecords, string? Error = null);

public enum AstmSessionState { Disconnected, Initializing, Neutral, Establishing, WaitingAfterNak, WaitingForPeerEnquiry, Receiving, WaitingForFrameReply, ReceiverInterruptHoldoff, Disposed }
public enum AstmSessionEndReason { Completed, TimedOut, Interrupted, Disconnected, Cancelled, Failed }

public sealed class AstmSessionEndedEventArgs : EventArgs
{
    public AstmSessionEndReason Reason { get; }
    public AstmSessionEndedEventArgs(AstmSessionEndReason reason) => Reason = reason;
}
