// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Security.Cryptography;
using System.Text;
using Innvt.Framework.Contracts.Crypto;
using Org.BouncyCastle.Crypto.Parameters;

namespace Godha.Core.Crypto;

/// <summary>
/// Constant-time NSA CNSA 2.0 &amp; RFC 8032 cryptographic facade backed directly by
/// <see cref="BouncyCastlePqcCryptoProvider"/> (<c>Innvt.Framework.Contracts.Crypto</c>,
/// <c>BouncyCastle.Cryptography &gt;= 2.7.0</c>):
/// <list type="bullet">
///   <item>Zero hand-rolled variable-time arbitrary-precision scalar arithmetic (SnV P0-2 compliant).</item>
///   <item>Strict canonical RFC 8032 Ed25519 verification rejecting <c>S &gt;= L</c> and small-order torsion keys.</item>
///   <item>NIST FIPS 204 <c>ML-DSA-87</c> &amp; domain-separated <c>CompositeEd25519MlDsa87</c> signing/verification.</item>
///   <item>Deterministic <see cref="CryptographicOperations.ZeroMemory"/> scrubbing of temporary secret buffers.</item>
/// </list>
/// </summary>
public static class GodhaEd25519
{
    private const string Base58Alphabet = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";

    private static readonly BouncyCastlePqcCryptoProvider PqcProvider = new();

    public static IPqcCryptoProvider Provider => PqcProvider;

    public readonly record struct Ed25519KeyPair(byte[] Seed32, byte[] PublicKey32, string DidKey);

    public readonly record struct MlDsa87KeyPair(byte[] Seed32, byte[] PublicKey2592, byte[] PrivateKey4896);

    public static Ed25519KeyPair GenerateKeyPair()
    {
        var seed = new byte[InnvtPqcConstants.Ed25519PrivateKeyBytes];
        try
        {
            RandomNumberGenerator.Fill(seed);
            return FromSeed(seed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    public static Ed25519KeyPair FromSeed(ReadOnlySpan<byte> seed32)
    {
        if (seed32.Length != InnvtPqcConstants.Ed25519PrivateKeyBytes)
            throw new ArgumentException("Ed25519 seed must be exactly 32 bytes.", nameof(seed32));

        var seedCopy = seed32.ToArray();
        var pub = DerivePublicKey(seedCopy);
        var did = EncodeDidKey(pub);
        return new Ed25519KeyPair(seedCopy, pub, did);
    }

    /// <summary>
    /// Demo/test fixture-only deterministic Ed25519 key derivation (SNV-207).
    /// NEVER call during live credential issuance; use <see cref="GenerateKeyPair"/> or vault/HSM-backed
    /// <see cref="FromSeed"/> instead.
    /// </summary>
    [Obsolete(
        "SNV-207: Demo/test fixture-only deterministic key derivation. NEVER call during live credential issuance; use GenerateKeyPair() or vault/HSM-backed FromSeed().",
        error: false,
        DiagnosticId = "GODHA001")]
    internal static Ed25519KeyPair FromDeterministicLabel(string seedLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seedLabel);
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes(seedLabel));
        try
        {
            return FromSeed(seed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    public static byte[] DerivePublicKey(ReadOnlySpan<byte> seed32)
    {
        if (seed32.Length != InnvtPqcConstants.Ed25519PrivateKeyBytes)
            throw new ArgumentException("Ed25519 seed must be exactly 32 bytes.", nameof(seed32));

        var seedCopy = seed32.ToArray();
        try
        {
            var priv = new Ed25519PrivateKeyParameters(seedCopy);
            return priv.GeneratePublicKey().GetEncoded();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seedCopy);
        }
    }

    public static MlDsa87KeyPair GenerateMlDsa87KeyPair()
    {
        var seed = new byte[InnvtPqcConstants.MlDsa87SeedBytes];
        try
        {
            RandomNumberGenerator.Fill(seed);
            return FromMlDsa87Seed(seed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    public static MlDsa87KeyPair FromMlDsa87Seed(ReadOnlySpan<byte> seed32)
    {
        if (seed32.Length != InnvtPqcConstants.MlDsa87SeedBytes)
            throw new ArgumentException("ML-DSA-87 seed must be exactly 32 bytes.", nameof(seed32));

        var seedCopy = seed32.ToArray();
        var (pub, priv) = PqcProvider.ImportMlDsa87FromSeed(seedCopy);
        return new MlDsa87KeyPair(seedCopy, pub, priv);
    }

    /// <summary>
    /// Demo/test fixture-only deterministic FIPS 204 ML-DSA-87 key derivation (SNV-207).
    /// NEVER call during live credential issuance; use <see cref="GenerateMlDsa87KeyPair"/> or vault/HSM-backed
    /// <see cref="FromMlDsa87Seed"/> instead.
    /// </summary>
    [Obsolete(
        "SNV-207: Demo/test fixture-only deterministic key derivation. NEVER call during live credential issuance; use GenerateMlDsa87KeyPair() or vault/HSM-backed FromMlDsa87Seed().",
        error: false,
        DiagnosticId = "GODHA001")]
    internal static MlDsa87KeyPair FromMlDsa87DeterministicLabel(string seedLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seedLabel);
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes(seedLabel));
        try
        {
            return FromMlDsa87Seed(seed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    public static byte[] Sign(ReadOnlySpan<byte> message, ReadOnlySpan<byte> seed32)
    {
        if (seed32.Length != InnvtPqcConstants.Ed25519PrivateKeyBytes)
            throw new ArgumentException("Ed25519 seed must be exactly 32 bytes.", nameof(seed32));

        return PqcProvider.Sign(InnvtPqcSignatureAlgorithm.Ed25519, seed32, message);
    }

    public static bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature64, ReadOnlySpan<byte> publicKey32)
    {
        if (signature64.Length != InnvtPqcConstants.Ed25519SignatureBytes ||
            publicKey32.Length != InnvtPqcConstants.Ed25519PublicKeyBytes)
        {
            return false;
        }

        return PqcProvider.Verify(InnvtPqcSignatureAlgorithm.Ed25519, publicKey32, message, signature64);
    }

    public static byte[] SignCompositeEd25519MlDsa87(
        ReadOnlySpan<byte> message,
        ReadOnlySpan<byte> ed25519Seed32,
        ReadOnlySpan<byte> mlDsa87SeedOrPrivateKey,
        ReadOnlySpan<byte> context)
    {
        if (ed25519Seed32.Length != InnvtPqcConstants.Ed25519PrivateKeyBytes)
            throw new ArgumentException("Ed25519 seed must be exactly 32 bytes.", nameof(ed25519Seed32));
        if (mlDsa87SeedOrPrivateKey.Length != InnvtPqcConstants.MlDsa87SeedBytes &&
            mlDsa87SeedOrPrivateKey.Length != InnvtPqcConstants.MlDsa87PrivateKeyBytes)
        {
            throw new ArgumentException(
                $"ML-DSA-87 key must be {InnvtPqcConstants.MlDsa87SeedBytes} or {InnvtPqcConstants.MlDsa87PrivateKeyBytes} bytes.",
                nameof(mlDsa87SeedOrPrivateKey));
        }

        var compositePriv = new byte[ed25519Seed32.Length + mlDsa87SeedOrPrivateKey.Length];
        try
        {
            ed25519Seed32.CopyTo(compositePriv.AsSpan());
            mlDsa87SeedOrPrivateKey.CopyTo(compositePriv.AsSpan(ed25519Seed32.Length));
            return PqcProvider.Sign(InnvtPqcSignatureAlgorithm.CompositeEd25519MlDsa87, compositePriv, message, context);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(compositePriv);
        }
    }

    public static bool VerifyCompositeEd25519MlDsa87(
        ReadOnlySpan<byte> message,
        ReadOnlySpan<byte> ed25519PublicKey32,
        ReadOnlySpan<byte> mlDsa87PublicKey2592,
        ReadOnlySpan<byte> compositeSignature4691,
        ReadOnlySpan<byte> context)
    {
        if (ed25519PublicKey32.Length != InnvtPqcConstants.Ed25519PublicKeyBytes ||
            mlDsa87PublicKey2592.Length != InnvtPqcConstants.MlDsa87PublicKeyBytes ||
            compositeSignature4691.Length != InnvtPqcConstants.CompositeEd25519MlDsa87SignatureBytes)
        {
            return false;
        }

        var compositePub = new byte[InnvtPqcConstants.CompositeEd25519MlDsa87PublicKeyBytes];
        ed25519PublicKey32.CopyTo(compositePub.AsSpan());
        mlDsa87PublicKey2592.CopyTo(compositePub.AsSpan(InnvtPqcConstants.Ed25519PublicKeyBytes));
        return PqcProvider.Verify(
            InnvtPqcSignatureAlgorithm.CompositeEd25519MlDsa87,
            compositePub,
            message,
            compositeSignature4691,
            context);
    }

    /// <summary>
    /// Encodes a 32-byte Ed25519 public key into a W3C <c>did:key:z6Mk...</c> identifier
    /// using multicodec <c>0xed 0x01</c> + Base58BTC.
    /// </summary>
    public static string EncodeDidKey(ReadOnlySpan<byte> publicKey32)
    {
        if (publicKey32.Length != InnvtPqcConstants.Ed25519PublicKeyBytes)
            throw new ArgumentException("Ed25519 public key must be 32 bytes.", nameof(publicKey32));

        var prefixed = new byte[34];
        prefixed[0] = 0xed;
        prefixed[1] = 0x01;
        publicKey32.CopyTo(prefixed.AsSpan(2));
        return "did:key:z" + EncodeBase58(prefixed);
    }

    public static bool TryDecodeDidKey(string? didKey, out byte[] publicKey32)
    {
        publicKey32 = [];
        if (string.IsNullOrWhiteSpace(didKey) || !didKey.StartsWith("did:key:z", StringComparison.Ordinal))
            return false;

        var multibase = didKey["did:key:z".Length..];
        var hashIdx = multibase.IndexOf('#', StringComparison.Ordinal);
        if (hashIdx >= 0)
            multibase = multibase[..hashIdx];

        if (!TryDecodeBase58(multibase, out var decoded))
            return false;

        if (decoded.Length != 34 || decoded[0] != 0xed || decoded[1] != 0x01)
            return false;

        publicKey32 = decoded[2..34];
        return true;
    }

    public static string ComputeSha256Hex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string ComputeSha256Hex(string utf8Text) =>
        ComputeSha256Hex(Encoding.UTF8.GetBytes(utf8Text));

    private static string EncodeBase58(ReadOnlySpan<byte> data)
    {
        var leadingZeros = 0;
        while (leadingZeros < data.Length && data[leadingZeros] == 0)
            leadingZeros++;

        var buf = data.ToArray();
        var digits = new List<char>(data.Length * 2);
        var start = leadingZeros;
        while (start < buf.Length)
        {
            var remainder = 0;
            for (var i = start; i < buf.Length; i++)
            {
                var value = (remainder << 8) + buf[i];
                buf[i] = (byte)(value / 58);
                remainder = value % 58;
            }
            digits.Add(Base58Alphabet[remainder]);
            while (start < buf.Length && buf[start] == 0)
                start++;
        }

        for (var i = 0; i < leadingZeros; i++)
            digits.Add('1');

        digits.Reverse();
        return new string(digits.ToArray());
    }

    private static bool TryDecodeBase58(string text, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(text))
            return false;

        var leadingOnes = 0;
        while (leadingOnes < text.Length && text[leadingOnes] == '1')
            leadingOnes++;

        var temp = new byte[text.Length];
        var length = 0;
        for (var i = leadingOnes; i < text.Length; i++)
        {
            var carry = Base58Alphabet.IndexOf(text[i], StringComparison.Ordinal);
            if (carry < 0)
                return false;

            for (var j = 0; j < length; j++)
            {
                carry += temp[j] * 58;
                temp[j] = (byte)(carry & 0xFF);
                carry >>= 8;
            }

            while (carry > 0)
            {
                temp[length++] = (byte)(carry & 0xFF);
                carry >>= 8;
            }
        }

        bytes = new byte[leadingOnes + length];
        for (var i = 0; i < length; i++)
            bytes[leadingOnes + i] = temp[length - 1 - i];

        return true;
    }
}
