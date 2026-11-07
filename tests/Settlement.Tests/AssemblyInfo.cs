using Xunit;

// Gerçek Postgres + gerçek broker kullanan testler tek tek koşar: MeterListener ve kuyruk
// izolasyonu test başına kurulur; paralel koşu sayaçları/kuyrukları karıştırır (Search deseni).
[assembly: CollectionBehavior(DisableTestParallelization = true)]
