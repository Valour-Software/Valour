namespace Valour.Shared.Models;

/// <summary>
/// Self-describing manifest served at /.well-known/valour-instance.
/// Clients read this at startup to learn the instance's hosts and which
/// optional services are available, adapting the UI accordingly. This is
/// also the node descriptor used by federation.
/// </summary>
public class InstanceManifest
{
    /// <summary>
    /// The current federation protocol version spoken by this server build.
    /// </summary>
    public const int CurrentProtocolVersion = ValourFederation.ProtocolVersion;

    /// <summary>
    /// The client protocol this build speaks. Raise it when clients and servers
    /// change how they work together, so each side can tell what the other
    /// supports. Protocol 1: every chat message is end-to-end encrypted, and the
    /// server refuses plain text. Protocol 2 reads hybrid post-quantum keys,
    /// signatures and sealed boxes.
    /// </summary>
    public const int CurrentClientProtocol = PostQuantumProtocol;

    public const int PostQuantumProtocol = 2;

    /// <summary>
    /// The oldest client protocol this build serves, reported to clients as
    /// <see cref="MinimumClientProtocol"/>. Raising <see cref="CurrentClientProtocol"/>
    /// does not raise this, so installed apps keep working while their store
    /// update is reviewed and rolled out. Raise it only when the server can no
    /// longer serve older clients, together with the wire contract baseline.
    /// See Docs/ClientCompatibility.md.
    /// </summary>
    public const int OldestSupportedClientProtocol = 1;

    /// <summary>
    /// The first client protocol at which the server accepts end-to-end
    /// encrypted messages. A server that reports an older
    /// <see cref="ClientProtocol"/> only accepts plain text, which current
    /// clients never send.
    /// </summary>
    public const int EncryptedMessagesProtocol = 1;

    /// <summary>
    /// Display name of the instance
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// Server version (assembly version)
    /// </summary>
    public string Version { get; set; }

    /// <summary>
    /// Federation protocol version this instance speaks
    /// </summary>
    public int ProtocolVersion { get; set; } = CurrentProtocolVersion;

    /// <summary>
    /// The oldest client protocol this server works with. A client with an
    /// older <see cref="CurrentClientProtocol"/> asks the person to update.
    /// </summary>
    public int MinimumClientProtocol { get; set; }

    /// <summary>
    /// The client protocol this server speaks, which is its build's
    /// <see cref="CurrentClientProtocol"/>. Servers from before client
    /// protocols do not send it, so it reads as zero. Clients check it for
    /// each community node they connect to.
    /// </summary>
    public int ClientProtocol { get; set; }

    /// <summary>
    /// True for the official Valour deployment; false for self-hosted instances
    /// and community nodes.
    /// </summary>
    public bool IsOfficial { get; set; }

    public InstanceHosts Hosts { get; set; }

    public InstanceCapabilities Capabilities { get; set; }

    /// <summary>
    /// Upload cap for users without a subscription, in bytes
    /// </summary>
    public long DefaultMaxUploadBytes { get; set; }

    /// <summary>Active staff-authored platform announcement, when present.</summary>
    public PlatformBanner PlatformBanner { get; set; }
}

public class InstanceHosts
{
    public string RootDomain { get; set; }
    public string App { get; set; }
    public string Api { get; set; }
    public string Threads { get; set; }
    public string Docs { get; set; }
    public string ContentCdn { get; set; }
    public string PublicCdn { get; set; }
}

/// <summary>
/// Which optional services this instance has configured. Clients hide or
/// disable the corresponding UI when a capability is off.
/// </summary>
public class InstanceCapabilities
{
    /// <summary>Whether this instance is configured as a federation hub.</summary>
    public bool FederationHub { get; set; }

    /// <summary>Whether this instance is configured as a federation community node.</summary>
    public bool FederationNode { get; set; }

    /// <summary>
    /// Transactional email (verification emails, password resets)
    /// </summary>
    public bool Email { get; set; }

    /// <summary>
    /// Stripe payments (subscriptions, Valour Credit purchases)
    /// </summary>
    public bool Payments { get; set; }

    /// <summary>
    /// Voice and video channels
    /// </summary>
    public bool Voice { get; set; }

    /// <summary>
    /// Wire id of the active voice backend ("realtimekit" | "livekit" | "none").
    /// The client uses this to load the matching interop module.
    /// </summary>
    public string VoiceProvider { get; set; } = "none";

    /// <summary>
    /// Backend connection endpoint the client needs up front, when applicable.
    /// The LiveKit SFU websocket URL (wss://...); empty for RealtimeKit (its SDK
    /// derives its own host) and when voice is disabled.
    /// </summary>
    public string VoiceEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// Push notifications (Web Push / FCM)
    /// </summary>
    public bool PushNotifications { get; set; }

    /// <summary>
    /// Media hash-match safety scanning
    /// </summary>
    public bool MediaSafety { get; set; }

    /// <summary>
    /// Whether new account registration is open
    /// </summary>
    public bool OpenRegistration { get; set; } = true;

    /// <summary>
    /// Whether clients should write hybrid post-quantum E2EE keys, logs,
    /// sealed boxes, and message envelopes. Clients always read both classical
    /// and post-quantum formats regardless of this flag.
    /// </summary>
    public bool PostQuantumE2ee { get; set; }
}
