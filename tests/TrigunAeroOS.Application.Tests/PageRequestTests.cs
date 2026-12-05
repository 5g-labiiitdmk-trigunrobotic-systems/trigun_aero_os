using TrigunAeroOS.Application.Abstractions.Persistence;

namespace TrigunAeroOS.Application.Tests;

public sealed class PageRequestTests
{
    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 0)]
    [InlineData(0, PageRequest.MaxPageSize + 1)]
    public void Rejects_out_of_range_values(int offset, int limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PageRequest(offset, limit));
    }

    [Fact]
    public void First_starts_at_zero()
    {
        var page = PageRequest.First(25);

        Assert.Equal(0, page.Offset);
        Assert.Equal(25, page.Limit);
    }
}
