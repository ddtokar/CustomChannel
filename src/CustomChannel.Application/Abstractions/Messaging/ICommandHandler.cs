using CustomChannel.Application.Abstractions.Results;

namespace CustomChannel.Application.Abstractions.Messaging;

/// <summary>
/// A command that, when handled, produces a value of type <typeparamref name="TResult"/>.
/// </summary>
public interface ICommand<TResult>;

/// <summary>
/// Handles one command type. The handler is resolved from DI by the command type;
/// <typeparamref name="TResult"/> only describes what a successful execution returns.
/// </summary>
public interface ICommandHandler<in TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken);
}
