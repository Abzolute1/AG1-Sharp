using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Binding and reading of the journal's value types, so each table states only its columns.</summary>
internal static class SqliteExtensions
{
    /// <summary>Declares the named parameters once; values are assigned with <c>Bind</c> before each execution.</summary>
    public static SqliteCommand Declare(this SqliteCommand command, params string[] names)
    {
        foreach (string name in names)
        {
            command.Parameters.Add(new SqliteParameter { ParameterName = name });
        }

        return command;
    }

    public static SqliteCommand Bind(this SqliteCommand command, string name, object? value)
    {
        command.Parameters[name].Value = value ?? DBNull.Value;
        return command;
    }

    public static SqliteCommand Bind(this SqliteCommand command, string name, Sha256Digest value) =>
        command.Bind(name, value.ToArray());

    public static SqliteCommand Bind(this SqliteCommand command, string name, Sha256Digest? value) =>
        command.Bind(name, value?.ToArray());

    public static SqliteCommand Bind(this SqliteCommand command, string name, DateTimeOffset value) =>
        command.Bind(name, UtcTimestamp.ToText(value));

    public static SqliteCommand Bind(this SqliteCommand command, string name, DateTimeOffset? value) =>
        command.Bind(name, value is { } instant ? UtcTimestamp.ToText(instant) : null);

    public static SqliteCommand Bind<T>(this SqliteCommand command, string name, T id)
        where T : struct, ITypedId<T> =>
        command.Bind(name, TypedId.Format(id));

    public static Sha256Digest GetDigest(this SqliteDataReader reader, int ordinal) =>
        new(reader.GetFieldValue<byte[]>(ordinal));

    public static Sha256Digest? GetNullableDigest(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDigest(ordinal);

    public static PolicyRevision GetPolicyRevision(this SqliteDataReader reader, int ordinal) =>
        new(reader.GetDigest(ordinal));

    public static DateTimeOffset GetInstant(this SqliteDataReader reader, int ordinal) =>
        UtcTimestamp.Parse(reader.GetString(ordinal));

    public static DateTimeOffset? GetNullableInstant(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInstant(ordinal);

    public static T GetId<T>(this SqliteDataReader reader, int ordinal)
        where T : struct, ITypedId<T> =>
        TypedId.Parse<T>(reader.GetString(ordinal));

    public static T GetEnum<T>(this SqliteDataReader reader, int ordinal)
        where T : struct, Enum =>
        Enum.Parse<T>(reader.GetString(ordinal));

    public static Seq GetSeq(this SqliteDataReader reader, int ordinal) => new(reader.GetInt64(ordinal));

    public static Seq? GetNullableSeq(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetSeq(ordinal);

    public static Epoch GetEpoch(this SqliteDataReader reader, int ordinal) => new(reader.GetInt32(ordinal));

    public static Epoch? GetNullableEpoch(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetEpoch(ordinal);

    public static string? GetNullableString(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
