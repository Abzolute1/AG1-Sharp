using Ag1.Probe.Run;

namespace Ag1.Probe.Tests.Run;

public sealed class ObserverTests
{
    [Fact]
    public void Measurement_needs_the_observer_and_stops_on_a_closed_or_wrong_pipe()
    {
        using var invalid = new MemoryStream([0]);
        Assert.Throws<InvalidDataException>(() => Progress.WaitForObserver(Stream.Null));
        Assert.Throws<InvalidDataException>(() => Progress.WaitForObserver(invalid));
    }

    [Fact]
    public void Only_the_baseline_acknowledgement_is_consumed()
    {
        using var stream = new MemoryStream([Progress.Observing, 2]);
        Progress.WaitForObserver(stream);
        Assert.Equal(2, stream.ReadByte());
    }
}
