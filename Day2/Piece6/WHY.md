# Why a Rich Quote Model?

A rich domain model keeps business rules inside the entity instead of leaving them to controllers or other external code.

In the previous anemic model, `Quote` mainly contained properties. Any caller could create a quote with an empty author, excessively long text, or modify its text after creation. The application had to rely on external validation, which could be missed in another endpoint or service.

The rich model improves this by making construction go through `Quote.Create(author, text)`. The factory trims and validates both values and returns either a valid Quote or a specific domain error. Private setters prevent external code from directly changing the properties. The Text property has no public modification method, so its value remains unchanged after creation. Soft deletion is handled through `SoftDelete()`, which changes the `IsDeleted` flag rather than physically removing the record.

For example, imagine another developer adds an import feature that creates quotes directly without using the API controller's validation. With an anemic model, that feature could save a quote with an empty author or text exceeding 1,000 characters. With the rich model, the factory rejects invalid data regardless of where the quote is created.

This makes the domain rules consistent, easier to test, and harder to bypass.