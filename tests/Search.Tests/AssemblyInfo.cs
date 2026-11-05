using Xunit;

// Gerçek broker + gerçek Mongo kullanan entegrasyon testleri tek tek koşar: MeterListener ve
// kuyruk izolasyonu test başına kurulur; paralel koşu aynı meter'dan gelen ölçümleri karıştırır.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
