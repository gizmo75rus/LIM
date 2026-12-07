namespace LIM.SharedKernel.Enums;

/// <summary>Профиль (протокол) взаимодействия с прибором.</summary>
public enum InstrumentProfile
{
    /// <summary>Стандартный ASTM.</summary>
    DefaultAstm = 0,

    /// <summary>Siemens Saphir 400 (ASTM с особенностями).</summary>
    Saphir400 = 1,

    /// <summary>Miura (ASTM с особенностями).</summary>
    Miura = 2,

    /// <summary>Beckman Coulter AU480 (STX/ETX).</summary>
    AU480 = 3,

    /// <summary>Metascan (ASTM с особым handshake).</summary>
    Metascan = 4,

    /// <summary>Стандартный HL7.</summary>
    DefaultHl7 = 5,

    /// <summary>Medical System (HL7).</summary>
    MedicalSystem = 6,

    /// <summary>Thermo Fisher Scientific (ASTM с кодировкой).</summary>
    ThermoFisherScentific = 7
}
