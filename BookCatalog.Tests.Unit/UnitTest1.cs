using System.Text.Json;
using BookCatalog.Api.Models;
using BookCatalog.Api.Services;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;

namespace BookCatalog.Tests.Unit;

public class FaultStateTests
{
    // 1
    [Test]
    public void FaultState_Is_Disabled_By_Default()
    {
        var state = new FaultState();

        Assert.That(state.Enabled, Is.False);
    }

    // 2
    [Test]
    public void FaultState_Can_Be_Enabled_And_Disabled()
    {
        var state = new FaultState();

        state.Enabled = true;
        Assert.That(state.Enabled, Is.True);

        state.Enabled = false;
        Assert.That(state.Enabled, Is.False);
    }
}

public class BookCacheTests
{
    private static IConfiguration CreateConfig() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDb:DatabaseName"] = "TestDb"
            })
            .Build();

    private static BookCache CreateCache(IDistributedCache cache) =>
        new(cache, new BookCacheOptions(TimeSpan.FromMinutes(1)), CreateConfig());

    private static IDistributedCache CreateMemoryCache() =>
        new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    // 3
    [Test]
    public async Task SetAsync_Then_GetAsync_Returns_The_Same_Book()
    {
        var bookCache = CreateCache(CreateMemoryCache());
        var book = new Book { Id = "42" };

        await bookCache.SetAsync(book, CancellationToken.None);
        var result = await bookCache.GetAsync("42", CancellationToken.None);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Id, Is.EqualTo("42"));
    }

    // 4
    [Test]
    public async Task GetAsync_Returns_Null_When_Book_Is_Not_Cached()
    {
        var bookCache = CreateCache(CreateMemoryCache());

        var result = await bookCache.GetAsync("nu-exista", CancellationToken.None);

        Assert.That(result, Is.Null);
    }

    // 5
    [Test]
    public async Task RemoveAsync_Uses_Key_With_Database_Name()
    {
        var mock = new Mock<IDistributedCache>();
        var bookCache = CreateCache(mock.Object);

        await bookCache.RemoveAsync("42", CancellationToken.None);

        mock.Verify(c => c.RemoveAsync("books:TestDb:42", It.IsAny<CancellationToken>()), Times.Once);
    }
}