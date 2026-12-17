using CustomChannel.Application.Messages;
using CustomChannel.Domain.Messages;
using Dapper;
using Npgsql;

namespace CustomChannel.Infrastructure.PostgreSql;

internal sealed class DapperReceivedMessageRepository(NpgsqlDataSource dataSource) : IReceivedMessageRepository
{
    private const string _insertSql =
        """
        INSERT INTO received_messages (message_id, text)
        VALUES (@MessageId, @Text);
        """;

    public async Task AddAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition(
            _insertSql,
            new { message.MessageId, message.Text },
            cancellationToken: cancellationToken));
    }
}
