namespace CustomChannel.Domain.Messages;

/// <summary>
/// A message received from the input channel. Contains only the fields the message actually carries.
/// </summary>
public sealed record ReceivedMessage(string MessageId, string Text);
