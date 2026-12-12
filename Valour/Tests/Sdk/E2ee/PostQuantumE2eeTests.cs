using System.Text;
using Valour.Sdk.E2ee;
using Xunit;

namespace Valour.Tests.Sdk.E2ee;

public class PostQuantumE2eeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void KeyBoxValidation_MatchesTheRecipientAndPayload(bool hybridUser, bool hybridDevice)
    {
        var user = hybridUser ? UserKeyPair.Generate(1) : UserKeyPair.GenerateClassical(1);
        var device = hybridDevice ? DeviceKeyPair.Generate() : DeviceKeyPair.GenerateClassical();
        var size = UserKeyPair.SerializedSize(hybridUser);
        var box = user.SealTo(1, device.PublicKeys);
        Assert.Equal(size, user.Serialize().Length);
        Assert.True(E2eeCrypto.IsKeyBox(box, hybridDevice, size));
        Assert.False(E2eeCrypto.IsKeyBox(box, !hybridDevice, size));
        Assert.False(E2eeCrypto.IsKeyBox(box[..^1], hybridDevice, size));
        Assert.False(E2eeCrypto.IsKeyBox([.. box, 0], hybridDevice, size));
        if (hybridDevice)
        {
            box[0] ^= 1;
            Assert.False(E2eeCrypto.IsKeyBox(box, hybridDevice, size));
        }

        var channel = ChannelKeySecret.Generate(42, 1).SealTo(1, user.PublicKey);
        Assert.True(E2eeCrypto.IsKeyBox(channel, hybridUser, E2eeCrypto.KeySize));
        Assert.False(E2eeCrypto.IsKeyBox(channel, !hybridUser, E2eeCrypto.KeySize));
    }

    [Fact]
    public void HybridAccount_RejectsClassicalRotation()
    {
        var device = DeviceKeyPair.Generate();
        var user = UserKeyPair.Generate(1);
        var state = UserKeyLogVerifier.Verify(42,
            [UserKeyLogBuilder.Genesis(42, device, "Laptop", user, null, 1000)]);
        var entry = UserKeyLogBuilder.RotateUserKey(state, device.DeviceId, device.Sign,
            UserKeyPair.GenerateClassical(2), user, 2000);
        Assert.Throws<E2eeVerificationException>(() => UserKeyLogVerifier.Apply(state, entry));
        Assert.Equal(1, state.UserKey.Generation);
    }

    [Fact]
    public void MlKem768_RoundTripsAndRejectsTampering()
    {
        var (seed, publicKey) = E2eeCrypto.GenerateMlKem768();
        Assert.Equal(E2eeCrypto.MlKem768SeedSize, seed.Length);
        Assert.Equal(E2eeCrypto.MlKem768PublicKeySize, publicKey.Length);
        Assert.Equal(publicKey, E2eeCrypto.MlKem768PublicKey(seed));

        var (ciphertext, shared1) = E2eeCrypto.MlKem768Encapsulate(publicKey);
        Assert.Equal(E2eeCrypto.MlKem768CiphertextSize, ciphertext.Length);
        Assert.Equal(E2eeCrypto.MlKem768SharedSecretSize, shared1.Length);

        var shared2 = E2eeCrypto.MlKem768Decapsulate(seed, ciphertext);
        Assert.Equal(shared1, shared2);

        // Implicit rejection: a tampered ciphertext produces a different secret.
        var tampered = (byte[])ciphertext.Clone();
        tampered[0] ^= 0xFF;
        Assert.NotEqual(shared1, E2eeCrypto.MlKem768Decapsulate(seed, tampered));
    }

    [Fact]
    public void MlDsa65_SignsVerifiesAndRejectsTampering()
    {
        var (seed, publicKey) = E2eeCrypto.GenerateMlDsa65();
        Assert.Equal(E2eeCrypto.MlDsa65SeedSize, seed.Length);
        Assert.Equal(E2eeCrypto.MlDsa65PublicKeySize, publicKey.Length);
        Assert.Equal(publicKey, E2eeCrypto.MlDsa65PublicKey(seed));

        var message = Encoding.UTF8.GetBytes("valour post-quantum signature test");
        var sig = E2eeCrypto.MlDsa65Sign(seed, message);
        Assert.Equal(E2eeCrypto.MlDsa65SignatureSize, sig.Length);
        Assert.True(E2eeCrypto.MlDsa65Verify(publicKey, message, sig));

        var tamperedMsg = (byte[])message.Clone();
        tamperedMsg[0] ^= 1;
        Assert.False(E2eeCrypto.MlDsa65Verify(publicKey, tamperedMsg, sig));

        var tamperedSig = (byte[])sig.Clone();
        tamperedSig[^1] ^= 1;
        Assert.False(E2eeCrypto.MlDsa65Verify(publicKey, message, tamperedSig));
    }

    [Fact]
    public void HybridSealedBox_RoundTripsBindsContextAndSupportsLegacyFallback()
    {
        var (xPriv, xPub) = E2eeCrypto.GenerateX25519();
        var (pqSeed, pqPub) = E2eeCrypto.GenerateMlKem768();
        var plaintext = Encoding.UTF8.GetBytes("secret channel key material");

        var hybridBox = E2eeCrypto.Seal(xPub, pqPub, plaintext, "ctx-a");
        Assert.True(E2eeCrypto.IsHybridSealedBox(hybridBox));
        Assert.Equal("VSB2"u8.ToArray(), hybridBox[..4]);

        // Opens with both private keys.
        Assert.Equal(plaintext, E2eeCrypto.Open(xPriv, pqSeed, hybridBox, "ctx-a"));

        // Rejects wrong context, wrong X25519 key, wrong ML-KEM key, and missing ML-KEM key.
        Assert.Throws<E2eeVerificationException>(() => E2eeCrypto.Open(xPriv, pqSeed, hybridBox, "ctx-b"));
        Assert.Throws<E2eeVerificationException>(() => E2eeCrypto.Open(xPriv, null, hybridBox, "ctx-a"));
        var (otherXPriv, _) = E2eeCrypto.GenerateX25519();
        var (otherPqSeed, _) = E2eeCrypto.GenerateMlKem768();
        Assert.Throws<E2eeVerificationException>(() => E2eeCrypto.Open(otherXPriv, pqSeed, hybridBox, "ctx-a"));
        Assert.Throws<E2eeVerificationException>(() => E2eeCrypto.Open(xPriv, otherPqSeed, hybridBox, "ctx-a"));

        // A PQ-capable key can still open a legacy v1 X25519 box sealed by an older client.
        var legacyBox = E2eeCrypto.Seal(xPub, plaintext, "ctx-a");
        Assert.False(E2eeCrypto.IsHybridSealedBox(legacyBox));
        Assert.Equal(plaintext, E2eeCrypto.Open(xPriv, pqSeed, legacyBox, "ctx-a"));
    }

    [Fact]
    public void HybridSignature_RequiresBothHalvesAndRejectsClassicalDowngrade()
    {
        var (edSeed, edPub) = E2eeCrypto.GenerateEd25519();
        var (pqSeed, pqPub) = E2eeCrypto.GenerateMlDsa65();
        var message = Encoding.UTF8.GetBytes("authenticated payload");

        var hybridSig = E2eeCrypto.Sign(edSeed, pqSeed, message);
        Assert.Equal(E2eeCrypto.HybridSignatureSize, hybridSig.Length);
        Assert.Equal("VSG2"u8.ToArray(), hybridSig[..4]);
        Assert.True(E2eeCrypto.Verify(edPub, pqPub, message, hybridSig));

        // Flipping a bit in the Ed25519 half fails verification.
        var badEd = (byte[])hybridSig.Clone();
        badEd[4] ^= 1;
        Assert.False(E2eeCrypto.Verify(edPub, pqPub, message, badEd));

        // Flipping a bit in the ML-DSA-65 half fails verification.
        var badPq = (byte[])hybridSig.Clone();
        badPq[4 + E2eeCrypto.SignatureSize] ^= 1;
        Assert.False(E2eeCrypto.Verify(edPub, pqPub, message, badPq));

        // Downgrade attack: a PQ-capable identity MUST reject a bare Ed25519 signature.
        var bareEdSig = E2eeCrypto.Sign(edSeed, message);
        Assert.True(E2eeCrypto.Verify(edPub, null, message, bareEdSig));
        Assert.False(E2eeCrypto.Verify(edPub, pqPub, message, bareEdSig));
    }

    [Fact]
    public void KeySerialization_RoundTripsBothClassicalAndPostQuantum()
    {
        var pqDevice = DeviceKeyPair.Generate();
        var pqDeviceBytes = pqDevice.Serialize();
        Assert.Equal("VDK2"u8.ToArray(), pqDeviceBytes[..4]);
        var pqDeviceRestored = DeviceKeyPair.Deserialize(pqDeviceBytes);
        Assert.Equal(pqDevice.DeviceId, pqDeviceRestored.DeviceId);
        Assert.Equal(pqDevice.PqSignPublicKey, pqDeviceRestored.PqSignPublicKey);
        Assert.Equal(pqDevice.PqEncryptPublicKey, pqDeviceRestored.PqEncryptPublicKey);

        var legacyDevice = DeviceKeyPair.GenerateClassical();
        var legacyDeviceBytes = legacyDevice.Serialize();
        Assert.Equal("VDK1"u8.ToArray(), legacyDeviceBytes[..4]);
        var legacyDeviceRestored = DeviceKeyPair.Deserialize(legacyDeviceBytes);
        Assert.Equal(legacyDevice.DeviceId, legacyDeviceRestored.DeviceId);
        Assert.False(legacyDeviceRestored.HasPostQuantum);

        var pqUser = UserKeyPair.Generate(3);
        var pqUserBytes = pqUser.Serialize();
        Assert.Equal("VUK2"u8.ToArray(), pqUserBytes[..4]);
        var pqUserRestored = UserKeyPair.Deserialize(pqUserBytes);
        Assert.Equal(pqUser.Generation, pqUserRestored.Generation);
        Assert.Equal(pqUser.PqEncryptPublicKey, pqUserRestored.PqEncryptPublicKey);

        var legacyUser = UserKeyPair.GenerateClassical(1);
        var legacyUserBytes = legacyUser.Serialize();
        Assert.Equal("VUK1"u8.ToArray(), legacyUserBytes[..4]);
        var legacyUserRestored = UserKeyPair.Deserialize(legacyUserBytes);
        Assert.Equal(legacyUser.Generation, legacyUserRestored.Generation);
        Assert.False(legacyUserRestored.HasPostQuantum);
    }

    [Fact]
    public void ClassicalAccount_UpgradesInPlaceToPostQuantumWithoutLosingHistory()
    {
        const long userId = 777;
        const long channelId = 500;
        const long planetId = 10;

        // 1. Account starts on a legacy classical device, user key, and recovery code.
        var oldDevice = DeviceKeyPair.GenerateClassical();
        var oldUserKey = UserKeyPair.GenerateClassical(1);
        var oldRecovery = RecoveryKey.GenerateClassical();
        var log = new List<UserKeyLogEntry>
        {
            UserKeyLogBuilder.Genesis(userId, oldDevice, "Old Phone", oldUserKey, oldRecovery, 1000)
        };
        Assert.Equal("VKL1"u8.ToArray(), log[0].Body[..4]);
        var state = UserKeyLogVerifier.Verify(userId, log);
        Assert.False(state.UserKey.HasPostQuantum);

        // 2. Old classical channel key + classical VME1 message.
        var ch1 = ChannelKeySecret.Generate(channelId, 1);
        var oldChannelBox = ch1.SealTo(userId, state.UserKey);
        Assert.False(E2eeCrypto.IsHybridSealedBox(oldChannelBox));
        var (oldEnv, _) = MessageCrypto.Seal(ch1, planetId, userId, oldDevice, E2eeCrypto.RandomBytes(16), 0, 0,
            "historical message before PQ", null, [], 1500);
        Assert.Equal("VME1"u8.ToArray(), oldEnv[..4]);

        // 3. In-place upgrade: old device rotates to a PQ UserKeyPair wrapping oldUserKey.
        var pqUserKey = UserKeyPair.Generate(2);
        var rotateEntry = UserKeyLogBuilder.RotateUserKey(state, oldDevice.DeviceId, oldDevice.Sign,
            pqUserKey, oldUserKey, 2000);
        Assert.Equal("VKL3"u8.ToArray(), rotateEntry.Body[..4]);
        log.Add(rotateEntry);
        state = UserKeyLogVerifier.Verify(userId, log);
        Assert.True(state.UserKey.HasPostQuantum);

        // 4. Add a new PQ device; seal pqUserKey to it with a hybrid VSB2 box.
        var pqDevice = DeviceKeyPair.Generate();
        var addEntry = UserKeyLogBuilder.AddDevice(state, oldDevice.DeviceId, oldDevice.Sign,
            UserKeyLogBuilder.Describe(userId, pqDevice, "New PQ Laptop"), 3000);
        Assert.Equal("VKL3"u8.ToArray(), addEntry.Body[..4]);
        log.Add(addEntry);
        state = UserKeyLogVerifier.Verify(userId, log);

        var pqUserBox = pqUserKey.SealTo(userId, pqDevice.PublicKeys);
        Assert.True(E2eeCrypto.IsHybridSealedBox(pqUserBox));
        var openedPqUserKey = UserKeyPair.OpenBox(userId, 2, pqDevice, pqUserBox);

        // 5. New PQ device unwraps the classical gen 1 user key and reads the historical VME1 message!
        var recoveredOldUserKey = openedPqUserKey.UnwrapPrevious(userId, state.PreviousUserKeyWrapped[2]);
        var openedCh1 = ChannelKeySecret.OpenBox(channelId, 1, userId, recoveredOldUserKey, oldChannelBox);
        var openedOldMsg = MessageCrypto.Open(oldEnv, openedCh1, state, DateTimeOffset.FromUnixTimeMilliseconds(1500).UtcDateTime);
        Assert.Equal("historical message before PQ", openedOldMsg.Payload.Content);

        // 6. New PQ channel generation (VCK3) sealed in VSB2 + new PQ message (VME2).
        var ch2 = ChannelKeySecret.Generate(channelId, 2);
        var (gen2Entry, gen2Record) = ChannelKeyGenerationBuilder.Create(ch2, planetId, userId, pqDevice,
            ChannelKeyRotationReason.Manual, 1, ch1, 4000, ChannelKeyTerms.Ungoverned(ChannelKeyPolicy.Direct, true));
        Assert.Equal("VCK3"u8.ToArray(), gen2Entry.Body[..4]);
        Assert.NotNull(gen2Record.SealPqPublicKey);
        ChannelKeyGenerationRecord.Verify(gen2Entry, state);

        var pqChannelBox = ch2.SealTo(userId, state.UserKey);
        Assert.True(E2eeCrypto.IsHybridSealedBox(pqChannelBox));
        var openedCh2 = ChannelKeySecret.OpenBox(channelId, 2, userId, openedPqUserKey, pqChannelBox);
        Assert.True(openedCh2.Matches(gen2Record));

        var (pqEnv, _) = MessageCrypto.Seal(ch2, planetId, userId, pqDevice, E2eeCrypto.RandomBytes(16), 0, 0,
            "post-quantum message", null, [], 4500);
        Assert.Equal("VME2"u8.ToArray(), pqEnv[..4]);
        var openedPqMsg = MessageCrypto.Open(pqEnv, openedCh2, state, DateTimeOffset.FromUnixTimeMilliseconds(4500).UtcDateTime);
        Assert.Equal("post-quantum message", openedPqMsg.Payload.Content);
    }

    [Fact]
    public void ServerSealing_SupportsHybridPqAndLegacyKeys()
    {
        var (edSeed, edPub) = E2eeCrypto.GenerateEd25519();
        var (pqSeed, pqPub) = E2eeCrypto.GenerateMlDsa65();
        var serverPub = E2eeCrypto.EncodeServerPublicKey(edPub, pqPub);
        Assert.True(E2eeCrypto.IsValidServerPublicKey(serverPub));

        var channelKey = ChannelKeySecret.Generate(42, 1);
        var sealedEnvelope = ServerSealing.Seal(
            channelKey.SealPublicKey, 42, 7, 1, ServerSealedKind.Webhook, 99, 5000,
            "hello from webhook", null, "srv-pq", data => E2eeCrypto.Sign(edSeed, pqSeed, data),
            channelKey.SealPqPublicKey);

        var (header, headerBytes, sealedPayload) = ServerSealing.Read(sealedEnvelope);
        Assert.Equal("VSH3"u8.ToArray(), headerBytes[..4]);
        Assert.True(E2eeCrypto.IsHybridSealedBox(sealedPayload));

        var opened = ServerSealing.Open(sealedEnvelope, channelKey, id => id == "srv-pq" ? serverPub : null);
        Assert.Equal("hello from webhook", opened.Content);

        // Legacy 32-byte server key + VSH2 + classical X25519 box still opens cleanly.
        var legacyEnvelope = ServerSealing.Seal(
            channelKey.SealPublicKey, 42, 7, 1, ServerSealedKind.Legacy, 99, 5000,
            "legacy history", null, "srv-old", data => E2eeCrypto.Sign(edSeed, data));
        var (_, legacyHeaderBytes, legacyPayload) = ServerSealing.Read(legacyEnvelope);
        Assert.Equal("VSH2"u8.ToArray(), legacyHeaderBytes[..4]);
        Assert.False(E2eeCrypto.IsHybridSealedBox(legacyPayload));

        var openedLegacy = ServerSealing.Open(legacyEnvelope, channelKey, id => id == "srv-old" ? edPub : null);
        Assert.Equal("legacy history", openedLegacy.Content);
    }

    [Fact]
    public void RolloutFlag_DefaultsToClassicalWritingWhileSupportingPqReading()
    {
        var capabilities = new Valour.Shared.Models.InstanceCapabilities();
        Assert.False(capabilities.PostQuantumE2ee);

        // When includePostQuantum is false (flag OFF), channel generations emit legacy VCK2.
        var device = DeviceKeyPair.GenerateClassical();
        var secret = ChannelKeySecret.Generate(101, 1);
        var (vck2Entry, vck2Record) = ChannelKeyGenerationBuilder.Create(secret, 1, 55, device,
            ChannelKeyRotationReason.Initial, 1, null, 1000,
            ChannelKeyTerms.Ungoverned(ChannelKeyPolicy.Direct, true), includePostQuantum: false);
        Assert.Equal("VCK2"u8.ToArray(), vck2Entry.Body[..4]);
        Assert.Null(vck2Record.SealPqPublicKey);

        // When includePostQuantum is true (flag ON), channel generations emit VCK3 with ML-KEM-768 key.
        var pqDevice = DeviceKeyPair.Generate();
        var (vck3Entry, vck3Record) = ChannelKeyGenerationBuilder.Create(secret, 1, 55, pqDevice,
            ChannelKeyRotationReason.Initial, 1, null, 1000,
            ChannelKeyTerms.Ungoverned(ChannelKeyPolicy.Direct, true), includePostQuantum: true);
        Assert.Equal("VCK3"u8.ToArray(), vck3Entry.Body[..4]);
        Assert.NotNull(vck3Record.SealPqPublicKey);
        Assert.Equal(E2eeCrypto.MlKem768PublicKeySize, vck3Record.SealPqPublicKey.Length);
        Assert.True(secret.Matches(vck2Record));
        Assert.True(secret.Matches(vck3Record));
    }
}
