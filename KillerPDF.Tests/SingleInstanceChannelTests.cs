using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KillerPDF.Services;
using Xunit;

namespace KillerPDF.Tests
{
    // BF-A008: one connected client must not be able to monopolize forwarding.
    public class SingleInstanceChannelTests
    {
        [Fact]
        public void ReadsOneLine()
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes("C:\\Docs\\a.pdf\r\nignored"));
            Assert.Equal("C:\\Docs\\a.pdf", SingleInstanceChannel.ReadMessage(stream, 1024, TimeSpan.FromSeconds(2)));
        }

        [Fact]
        public void RejectsOversizedAndUnterminatedMessages()
        {
            using var big = new MemoryStream(new byte[5000]);
            Assert.Null(SingleInstanceChannel.ReadMessage(big, 4096, TimeSpan.FromSeconds(2)));
            using var partial = new MemoryStream(Encoding.UTF8.GetBytes("no newline"));
            Assert.Null(SingleInstanceChannel.ReadMessage(partial, 4096, TimeSpan.FromSeconds(2)));
        }

        // .NET's CurrentUserOnly compares the pipe owner with the token's Owner, which is Administrators in an
        // elevated token, while the server always sets the user's own SID as owner. Elevated, every forward
        // failed: a new window per file, and Images to PDF made one PDF per image. The sender checks the
        // owner against the user SID itself.
        [Fact]
        public void SenderAcceptsOnlyAPipeOwnedByTheUser()
        {
            var user = WindowsIdentity.GetCurrent().User!;
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            Assert.True(SingleInstanceChannel.IsOwnedBy(user, user));
            Assert.False(SingleInstanceChannel.IsOwnedBy(admins, user));
            Assert.False(SingleInstanceChannel.IsOwnedBy(null, user));
            Assert.False(SingleInstanceChannel.IsOwnedBy(user, null));
        }

        [Fact]
        public void SenderDoesNotUseTheTokenOwnerCheck()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KillerPDF.sln"))) dir = dir.Parent;
            string source = File.ReadAllText(Path.Combine(dir!.FullName, "Services", "SingleInstanceChannel.cs"));
            Assert.DoesNotContain("PipeOptions.CurrentUserOnly", source);
            Assert.Contains("IsOwnedBy(", source);
        }

        [Fact]
        public void SilentClientIsDroppedAndTheNextOneIsServed()
        {
            var channel = new SingleInstanceChannel("KillerPDF.Test." + Guid.NewGuid().ToString("N"),
                WindowsIdentity.GetCurrent().User!.Value, 0);
            string? second = null;
            var server = Task.Run(() =>
            {
                for (int connection = 0; connection < 2; connection++)
                {
                    using var pipe = channel.CreateServer();
                    pipe.WaitForConnection();
                    string? message = SingleInstanceChannel.ReadMessage(pipe, 1024, TimeSpan.FromMilliseconds(300));
                    if (connection == 1) second = message;
                }
            });

            using (var silent = new NamedPipeClientStream(".", channel.PipeName, PipeDirection.Out))
            {
                silent.Connect(3000);
                Thread.Sleep(600);   // say nothing past the deadline
            }
            Assert.True(SpinWait.SpinUntil(() => channel.TrySend("C:\\next.pdf", 500), TimeSpan.FromSeconds(5)));
            Assert.True(server.Wait(TimeSpan.FromSeconds(5)));
            Assert.Equal("C:\\next.pdf", second);
        }
    }
}
