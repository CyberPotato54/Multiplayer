using System;

namespace Multiplayer.Common;

/// <summary>
/// A failure that stops the start of the standalone server. Server.cs logs its message, sets exit code 1 and returns.
/// The message holds no secret and no text from a file or a client.
/// </summary>
public class ServerStartException(string message) : Exception(message);
