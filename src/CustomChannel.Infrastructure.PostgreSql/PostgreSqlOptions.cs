namespace CustomChannel.Infrastructure.PostgreSql;

internal sealed class PostgreSqlOptions
{
    public const string ConnectionStringName = "PostgreSql";

    public string ConnectionString { get; set; } = string.Empty;
}
