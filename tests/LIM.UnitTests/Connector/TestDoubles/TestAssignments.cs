namespace LIM.UnitTests.Connector.TestDoubles;

internal static class TestAssignments
{
    public static OrderQueryResult Create(Guid instrument, string barcode,
        BiomaterialType material = BiomaterialType.Serum, Sex sex = Sex.Unknown,
        params (string Assay, string Code)[] tests)
    {
        var mappings = tests.Select(test => new InstrumentTestMappingData
        {
            ConsumerInstrumentId = instrument, TestId = Guid.NewGuid(),
            InstrumentTestCode = test.Code, InstrumentAssayNumber = test.Assay
        }).ToArray();
        return new OrderQueryResult
        {
            IsReady = true,
            Orders = new[] { new OrderData
            {
                Id = Guid.NewGuid(), ConsumerInstrumentId = instrument,
                Specimen = new SpecimenData { Barcode = barcode, BiomaterialType = material },
                PatientContext = new PatientContextData { Sex = sex },
                Tests = mappings.Select(mapping => new OrderedTestData { Id = Guid.NewGuid(), TestId = mapping.TestId }).ToArray()
            } },
            TestMappings = mappings
        };
    }

    public static OrderQueryResult Combine(IEnumerable<OrderQueryResult> snapshots) => new()
    {
        IsReady = true,
        Orders = snapshots.SelectMany(snapshot => snapshot.Orders).ToArray(),
        TestMappings = snapshots.SelectMany(snapshot => snapshot.TestMappings).ToArray()
    };
}
