using Xunit;

// Integration fixtures share one mutable PostgreSQL database and snapshot state.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
