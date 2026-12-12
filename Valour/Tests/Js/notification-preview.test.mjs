import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';

// The service worker loads these as classic scripts with importScripts, so
// they run here the same way, in the global scope.
for (const script of ['lib/noble-chacha.js', 'notification-preview.js']) {
    const url = new URL(`../../Client.Blazor/wwwroot/${script}`, import.meta.url);
    vm.runInThisContext(await readFile(url, 'utf8'), { filename: url.pathname });
}

const preview = globalThis.ValourNotificationPreview;
const vector = JSON.parse(await readFile(new URL('../Fixtures/notification-preview-vector.json', import.meta.url)));

test('messages sealed by the SDK decrypt to the same notification text', async () => {
    for (const message of vector.messages) {
        const decrypted = await preview.decryptPreview(vector.keySet, vector.planetId, vector.channelId, message.envelope);
        assert.equal(preview.describe(decrypted), message.text);
    }
});

test('markdown is flattened with the SDK rules', () => {
    for (const { input, expected } of vector.formatCases)
        assert.equal(preview.formatText(input), expected, JSON.stringify(input));
});

test('the payload must name the channel and planet the message was sealed for', async () => {
    const { envelope } = vector.messages[0];
    const otherChannel = (BigInt(vector.channelId) + 1n).toString();

    assert.equal(await preview.decryptPreview(vector.keySet, vector.planetId, otherChannel, envelope), null);
    assert.equal(await preview.decryptPreview(vector.keySet, '0', vector.channelId, envelope), null);
});

test('missing keys and tampered envelopes give no text', async () => {
    const { envelope } = vector.messages[0];
    const emptySet = JSON.stringify({ v: 1, u: '1', keys: [] });
    assert.equal(await preview.decryptPreview(emptySet, vector.planetId, vector.channelId, envelope), null);
    assert.equal(await preview.decryptPreview(null, vector.planetId, vector.channelId, envelope), null);

    // Flip a byte inside the encrypted body. The signature at the end is not checked.
    const bytes = Buffer.from(envelope, 'base64');
    bytes[bytes.length - 80] ^= 1;
    assert.equal(await preview.decryptPreview(vector.keySet, vector.planetId, vector.channelId,
        bytes.toString('base64')), null);

    assert.equal(await preview.decryptPreview(vector.keySet, vector.planetId, vector.channelId, 'AAAA'), null);
    assert.equal(await preview.decryptPreview(vector.keySet, vector.planetId, vector.channelId, 'not base64!'), null);
});

test('a payload without an envelope keeps the server body', async () => {
    assert.equal(await preview.textForPayload({ channelId: vector.channelId, message: 'Encrypted message' }), null);
});

test('compact VNP1 previews keep the encrypted body and reject trailing bytes', async () => {
    const original = Buffer.from(vector.messages[0].envelope, 'base64');
    const compact = Buffer.concat([Buffer.from('VNP1'), original.subarray(4, -64)]);
    const read = bytes => preview.decryptPreview(vector.keySet, vector.planetId, vector.channelId,
        bytes.toString('base64'));
    assert.equal(preview.describe(await read(compact)), vector.messages[0].text);
    assert.equal(await read(Buffer.concat([compact, Buffer.of(0)])), null);
    compact[compact.length - 1] ^= 1;
    assert.equal(await read(compact), null);
});

test('VME2 post-quantum hybrid-signed envelopes decrypt to the same notification text', async () => {
    const vme1 = Buffer.from(vector.messages[0].envelope, 'base64');
    // VME1 layout: "VME1" (4) || headerLen (4) || header || bodyLen (4) || body || sig (64)
    const bodyAndHeader = vme1.subarray(4, vme1.length - 64);
    const pqSigLen = 4 + 64 + 3309; // VSG2 hybrid signature length
    const sigLenBuf = Buffer.alloc(4);
    sigLenBuf.writeInt32BE(pqSigLen, 0);
    const fakeHybridSig = Buffer.concat([Buffer.from('VSG2', 'ascii'), Buffer.alloc(pqSigLen - 4, 0xAB)]);
    const vme2 = Buffer.concat([Buffer.from('VME2', 'ascii'), bodyAndHeader, sigLenBuf, fakeHybridSig]);

    const decrypted = await preview.decryptPreview(vector.keySet, vector.planetId, vector.channelId,
        vme2.toString('base64'));
    assert.equal(preview.describe(decrypted), vector.messages[0].text);
});
