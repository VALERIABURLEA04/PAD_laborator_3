using BookCatalog.Gateway.Services;

namespace BookCatalog.Tests.Unit;

// Teste unitare pentru logica Smart Proxy-ului (gateway-ul).
// Nu au nevoie de rețea, Docker sau bază de date: verifică doar clasele în memorie.
public class GatewayLogicTests
{
    private static BackendPool CreatePool(params string[] ids)
    {
        var pool = new BackendPool(new GatewayOptions());
        pool.Apply(ids.Select(id => new DiscoveredService(
            id, "bookcatalog-api", $"http://{id}:8080", "up", 0, 1)).ToList());
        return pool;
    }

    // 1. Circuit breaker: după 3 eșecuri la rând circuitul se deschide și instanța nu mai primește cereri.
    [Test]
    public void CircuitBreaker_Opens_After_Threshold_Failures()
    {
        var circuit = new CircuitBreaker(threshold: 3, openDuration: TimeSpan.FromSeconds(15));

        circuit.RecordFailure();
        circuit.RecordFailure();
        Assert.That(circuit.State, Is.EqualTo(CircuitState.Closed), "2 eșecuri nu ajung pentru deschidere");

        circuit.RecordFailure();
        Assert.That(circuit.State, Is.EqualTo(CircuitState.Open));
        Assert.That(circuit.TryAcquire(), Is.False, "un circuit OPEN nu lasă cereri să treacă");
        Assert.That(circuit.TimesOpened, Is.EqualTo(1));
    }

    // 2. Circuit breaker: după timpul de așteptare devine HALF-OPEN, lasă o singură cerere de probă,
    //    iar dacă ea reușește circuitul se închide la loc.
    [Test]
    public async Task CircuitBreaker_HalfOpen_Allows_One_Trial_And_Closes_On_Success()
    {
        var circuit = new CircuitBreaker(threshold: 1, openDuration: TimeSpan.FromMilliseconds(100));
        circuit.RecordFailure();
        Assert.That(circuit.State, Is.EqualTo(CircuitState.Open));

        await Task.Delay(200);
        Assert.That(circuit.State, Is.EqualTo(CircuitState.HalfOpen));
        Assert.That(circuit.TryAcquire(), Is.True, "prima cerere de probă trece");
        Assert.That(circuit.TryAcquire(), Is.False, "a doua cerere așteaptă rezultatul probei");

        circuit.RecordSuccess();
        Assert.That(circuit.State, Is.EqualTo(CircuitState.Closed));
        Assert.That(circuit.ConsecutiveFailures, Is.EqualTo(0));
    }

    // 3. Coada cu priorități: cu un singur loc ocupat, cererea HIGH primește locul eliberat
    //    înaintea cererii LOW, deși LOW a intrat prima în coadă.
    [Test]
    public async Task PriorityGate_Serves_High_Before_Low()
    {
        var gate = new PriorityGate(new GatewayOptions { MaxConcurrency = 1 });
        var first = await gate.EnterAsync(RequestPriority.Normal, CancellationToken.None);

        var low = gate.EnterAsync(RequestPriority.Low, CancellationToken.None);
        var high = gate.EnterAsync(RequestPriority.High, CancellationToken.None);
        Assert.That(low.IsCompleted || high.IsCompleted, Is.False, "ambele așteaptă cât timp locul e ocupat");

        first.Dispose();
        var highLease = await high.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.That(low.IsCompleted, Is.False, "HIGH a primit locul liber, LOW încă așteaptă");

        highLease.Dispose();
        var lowLease = await low.WaitAsync(TimeSpan.FromSeconds(2));
        lowLease.Dispose();
    }

    // 4. Round robin: fiecare cerere începe cu altă instanță, iar o instanță căzută (health DOWN) nu e aleasă.
    [Test]
    public void BackendPool_RoundRobin_Rotates_And_Skips_Unhealthy()
    {
        var pool = CreatePool("api1", "api2", "api3");

        var firstChoices = Enumerable.Range(0, 3).Select(_ => pool.Order(null)[0].Id).ToList();
        Assert.That(firstChoices, Is.EquivalentTo(new[] { "api1", "api2", "api3" }),
            "în 3 cereri fiecare instanță e aleasă o dată");

        pool.Find("api2")!.Healthy = false;
        for (var i = 0; i < 6; i++)
            Assert.That(pool.Order(null).Select(b => b.Id), Does.Not.Contain("api2"));
    }

    // 5. Sticky: același client (X-Client-Id) ajunge mereu pe aceeași instanță, iar clienți diferiți
    //    se împart pe instanțe diferite.
    [Test]
    public void BackendPool_Sticky_Keeps_Client_On_Same_Backend()
    {
        var pool = CreatePool("api1", "api2", "api3");

        var chosen = pool.Order("client-42")[0].Id;
        for (var i = 0; i < 10; i++)
            Assert.That(pool.Order("client-42")[0].Id, Is.EqualTo(chosen));

        var spread = Enumerable.Range(0, 30).Select(i => pool.Order($"client-{i}")[0].Id).Distinct().Count();
        Assert.That(spread, Is.GreaterThan(1), "clienți diferiți nu ajung toți pe același nod");
    }
}
