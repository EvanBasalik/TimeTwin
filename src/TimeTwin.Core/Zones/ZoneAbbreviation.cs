namespace TimeTwin.Core.Zones;

/// <summary>
/// Maps one time-zone abbreviation to one IANA zone.
/// </summary>
/// <param name="Abbreviation">The abbreviation, for example <c>EST</c>. Matching is case-sensitive.</param>
/// <param name="IanaId">The IANA zone ID, for example <c>America/New_York</c>.</param>
/// <param name="FixedOffsetMinutes">
/// The fixed UTC offset that the abbreviation names, for example -300 for EST.
/// Null for a generic abbreviation such as ET, which always follows the IANA zone.
/// </param>
public sealed record ZoneAbbreviation(string Abbreviation, string IanaId, int? FixedOffsetMinutes);
