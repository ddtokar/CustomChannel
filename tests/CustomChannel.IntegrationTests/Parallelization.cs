// Fixtures and test cases run in parallel. This is safe because every test keeps its state in locals (no fixture fields)
// and is isolated by data, not by ordering: new GUIDs in the shared PostgreSQL, its own application instance
// (CustomChannelApiFactory) and its own Pub/Sub topic + subscription (AudienceExportTopicProbe) in the shared emulator.
[assembly: Parallelizable(ParallelScope.All)]
