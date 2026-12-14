namespace Ag1.Contracts.Events;

// Journal schema 8 (plan revision 90, design notes C35): that a secret was set or deleted, on the journal's
// own stream. Never a value: a kind, a name and an 8-hex fingerprint keyed per install, so that equal values in two
// installs do not match.

/// <summary><c>secret.set</c>: a value was stored under <paramref name="Kind"/>/<paramref name="Name"/>.</summary>
/// <param name="Kind">The secret's kind, for example <c>provider</c>.</param>
/// <param name="Name">Its name within the kind, for example <c>anthropic</c>.</param>
/// <param name="Fingerprint">The first 8 hex characters of an HMAC of the value under the install's key.</param>
public sealed record SecretSet(string Kind, string Name, string Fingerprint) : EventPayload;

/// <summary><c>secret.deleted</c>: the value under <paramref name="Kind"/>/<paramref name="Name"/> was removed, wherever it was kept.</summary>
/// <param name="Kind">The secret's kind.</param>
/// <param name="Name">Its name within the kind.</param>
public sealed record SecretDeleted(string Kind, string Name) : EventPayload;
