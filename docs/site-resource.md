# Site Resource

A resource in a site, e.g. a quarry, a mine, a water source, etc.

- `eid` (`string`): the entity identifier for this resource, if any.
- `type`\* (`string`): the type of the resource, e.g. "quarry", "mine", "water source", etc.
- `tag` (`string`): an arbitrary value used to classify or group resources.
- `features` (`string[]`): the list of features for this resource.
- `location` (🧱 [`AssertedLocation`](https://github.com/vedph/cadmus-geo/blob/master/docs/asserted-location.md)): the asserted location of the resource within its site.
- `dates` (🧱 [`AssertedHistoricalDate[]`](https://github.com/vedph/cadmus-core/blob/master/docs/models/general/asserted-historical-date.md)): the asserted historical date(s) associated with the resource.
- `counts` (🧱 [`DecoratedCount[]`](https://github.com/vedph/cadmus-core/blob/master/docs/models/general/decorated-count.md)): the collection of decorated counts associated with the resource, e.g. the estimated income in talents, the number of marble blocks found in a quarry, etc.
- `references` (🧱 [`DocReference[]`](https://github.com/vedph/cadmus-core/blob/master/docs/models/general/doc-reference.md)): the collection of document references for this resource.
- `note` (`string`): an optional free text note for this resource.
