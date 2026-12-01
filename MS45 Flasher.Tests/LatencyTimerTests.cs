using System;
using System.IO;
using MS45_Flasher;
using Xunit;

namespace MS45_Flasher.Tests
{
    //Fake /sys/bus/usb-serial/devices and /proc trees in a temp folder
    public class LatencyTimerTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "latency-" + Guid.NewGuid().ToString("N"));
        private readonly string _sys, _proc, _device, _timer;
        private const int OwnPid = 100;

        public LatencyTimerTests()
        {
            _sys = Path.Combine(_root, "sys");
            _proc = Path.Combine(_root, "proc");
            _device = Path.Combine(_root, "dev", "ttyUSB0");
            Directory.CreateDirectory(Path.Combine(_sys, "ttyUSB0"));
            Directory.CreateDirectory(_proc);
            Directory.CreateDirectory(Path.GetDirectoryName(_device));
            File.WriteAllText(_device, "");
            _timer = Path.Combine(_sys, "ttyUSB0", "latency_timer");
            File.WriteAllText(_timer, "16\n");
        }

        public void Dispose() => Directory.Delete(_root, true);

        private int TimerMs() => int.Parse(File.ReadAllText(_timer).Trim());

        private void OpenPortIn(int pid)
        {
            string fd = Path.Combine(_proc, pid.ToString(), "fd");
            Directory.CreateDirectory(fd);
            File.CreateSymbolicLink(Path.Combine(fd, "3"), _device);
        }

        private LatencyTimer Apply() => LatencyTimer.Apply(_device, _sys, _proc, OwnPid);

        [Fact]
        public void SetsOneMsAndRestoresTheOldValue()
        {
            using (LatencyTimer timer = Apply())
            {
                Assert.True(timer.Changed);
                Assert.Null(timer.Message);
                Assert.Equal(1, TimerMs());
            }
            Assert.Equal(16, TimerMs());
        }

        [Fact]
        public void LeftAloneWhileAnotherProcessHasThePortOpen()
        {
            OpenPortIn(200);
            using LatencyTimer timer = Apply();
            Assert.False(timer.Changed);
            Assert.Contains("200", timer.Message);
            Assert.Equal(16, TimerMs());
        }

        [Fact]
        public void OwnProcessHoldingThePortDoesNotCount()
        {
            OpenPortIn(OwnPid);
            using LatencyTimer timer = Apply();
            Assert.True(timer.Changed);
        }

        [Fact]
        public void AlreadyOneMsIsLeftAsItIs()
        {
            File.WriteAllText(_timer, "1");
            using (LatencyTimer timer = Apply())
                Assert.False(timer.Changed);
            Assert.Equal(1, TimerMs());
        }

        [Fact]
        public void NoTimerMeansNothingToDo()
        {
            File.Delete(_timer);
            using LatencyTimer timer = Apply();
            Assert.False(timer.Changed);
            Assert.Null(timer.Message);
        }

        [Fact]
        public void SomeoneElsesChangeMeanwhileIsNotOverwritten()
        {
            using (LatencyTimer timer = Apply())
                File.WriteAllText(_timer, "8");
            Assert.Equal(8, TimerMs());
        }

        [Fact]
        public void PortGivenAsSymlinkIsResolved()
        {
            string byId = Path.Combine(_root, "dev", "by-id-cable");
            File.CreateSymbolicLink(byId, _device);
            using (LatencyTimer timer = LatencyTimer.Apply(byId, _sys, _proc, OwnPid))
                Assert.Equal(1, TimerMs());
            Assert.Equal(16, TimerMs());
        }
    }
}
