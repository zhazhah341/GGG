using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace LocalHarness.Tools
{
    public sealed class WorkspaceFileSnapshot
    {
        public byte[] Content { get; set; }
        public string Sha256 { get; set; }
        public long Length { get; set; }
    }

    public sealed class WorkspaceFileService
    {
        private readonly WorkspacePathPolicy _policy;
        private readonly long _maxBytes;

        public WorkspaceFileService(WorkspacePathPolicy policy, long maxBytes)
        {
            _policy = policy ?? throw new ArgumentNullException("policy");
            if (maxBytes <= 0) throw new ArgumentOutOfRangeException("maxBytes");
            _maxBytes = maxBytes;
        }

        public Task<WorkspaceFileSnapshot> ReadSnapshotAsync(string relativePath, CancellationToken ct)
        {
            return Task.Run(delegate
            {
                ct.ThrowIfCancellationRequested();
                string path = _policy.Resolve(relativePath);
                _policy.RejectReparsePoints(path);
                byte[] bytes;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length > _maxBytes) throw new InvalidOperationException("FILE_TOO_LARGE");
                    if (stream.Length > Int32.MaxValue) throw new InvalidOperationException("FILE_TOO_LARGE");
                    bytes = new byte[checked((int)stream.Length)];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        ct.ThrowIfCancellationRequested();
                        int read = stream.Read(bytes, offset, bytes.Length - offset);
                        if (read == 0) throw new EndOfStreamException();
                        offset += read;
                    }
                }
                return new WorkspaceFileSnapshot { Content = bytes, Length = bytes.Length, Sha256 = Hash(bytes) };
            }, ct);
        }

        public Task CreateNewAsync(string relativePath, byte[] content, CancellationToken ct)
        {
            return Task.Run(delegate
            {
                ct.ThrowIfCancellationRequested();
                ValidateContent(content);
                string target = _policy.Resolve(relativePath);
                string directory = Path.GetDirectoryName(target);
                if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
                _policy.RejectReparsePoints(target);
                string temp = Path.Combine(directory, ".lh-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(content, 0, content.Length);
                        stream.Flush(true);
                    }
                    ct.ThrowIfCancellationRequested();
                    // Same-directory move; fails if destination already exists.
                    File.Move(temp, target);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }, ct);
        }

        public Task ReplaceAsync(string relativePath, byte[] content, string expectedSha256, CancellationToken ct)
        {
            return Task.Run(delegate
            {
                ct.ThrowIfCancellationRequested();
                ValidateContent(content);
                if (String.IsNullOrWhiteSpace(expectedSha256) || expectedSha256.Length != 64)
                    throw new InvalidOperationException("EXPECTED_HASH_INVALID");
                string target = _policy.Resolve(relativePath);
                _policy.RejectReparsePoints(target);
                string directory = Path.GetDirectoryName(target);
                string temp = Path.Combine(directory, ".lh-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(content, 0, content.Length);
                        stream.Flush(true);
                    }

                    // Best-effort compare-before-replace. A hostile concurrent writer can race this check.
                    string actual;
                    using (FileStream source = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (source.Length > _maxBytes) throw new InvalidOperationException("FILE_TOO_LARGE");
                        using (SHA256 sha = SHA256.Create())
                            actual = BitConverter.ToString(sha.ComputeHash(source)).Replace("-", "").ToLowerInvariant();
                    }
                    if (!String.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("FILE_CHANGED");

                    ct.ThrowIfCancellationRequested();
                    File.Replace(temp, target, null);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }, ct);
        }

        private void ValidateContent(byte[] content)
        {
            if (content == null) throw new ArgumentNullException("content");
            if (content.LongLength > _maxBytes) throw new InvalidOperationException("FILE_TOO_LARGE");
        }

        private static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}