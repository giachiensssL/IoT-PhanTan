# TEST REPORT

**Test Command:** `dotnet test`  
**Date:** 2026-12-30  
**Result:** **16 Passed, 0 Failed, 0 Skipped (Total: 16)**

## Covered Scenarios (`IoTMonitoring.Tests/SensorsAndWorkerTests.cs`)
1. `RegisterAndListSensors_Works` — sensor registration & listing (`201 Created`, `200 OK`).
2. `RegisterDuplicateSensor_ReturnsConflict` — duplicate `SensorCode` rejected (`409 Conflict`).
3. `RegisterInvalidThreshold_ReturnsBadRequest` — `MinThreshold > MaxThreshold` rejected (`400 BadRequest`).
4. `IngestReading_PublishesToQueue_AndReturnsAccepted` — reading published to queue (`202 Accepted`).
5. `IngestReading_UnknownSensor_ReturnsNotFound` — unknown sensor ID rejected (`404 NotFound`).
6. `IngestReading_WhenRabbitMqUnavailable_Returns503` — infrastructure failure handling (`503 ServiceUnavailable`).
7. `UpdateThreshold_ValidAndInvalid_Works` — `PATCH /sensors/{id}/threshold` validation.
8. `GetLatestAndHistoryReadings_FilterByTimeRange` — latest reading & time-range history query.
9. `GetAllReadings_InvalidDateRange_ReturnsBadRequest` — `from > to` rejected (`400 BadRequest`).
10. `GetAnalytics_ComputesAggregationsFromMeasurements` — real `SensorMeasurements` aggregation.
11. `MonitorWorker_ProcessMessage_IdempotencyAndAlertLifecycle` — `MessageId` deduplication, alert deduplication, and auto-resolve on recovery.
12. `MonitorWorker_EvaluateThreshold_DetectsExceededValues` (5 `[Theory]` cases) — normal, boundary (`18.0`, `35.0`), critical (`38.5`), and warning (`15.0`).

## Notes
- Unit & worker-logic tests run against EF Core `InMemoryDatabase` and mock/failing RabbitMQ publishers.
- Full containerized E2E execution (`docker compose up --build`) was validated for syntax (`docker compose config` exit 0); live container startup depends on local Docker daemon resources and `.env` credentials.
