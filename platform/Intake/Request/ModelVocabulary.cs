namespace Platform.Intake.Request;

/// <summary>
/// The words the MODEL is shown in the tool's description. Kept as compile-time text (attributes need constants), and checked against the
/// real Terms and Locations by tests so they cannot drift apart.
/// </summary>
public static class ModelVocabulary
{
    public const string Terms = "flight (air travel), hotel (accommodation), cruise (a sea or river voyage), car (rental car), activity (tours, lift passes and similar), all-inclusive (meals and drinks included)";
    public const string Regions = "Alaska, Asia, Caribbean, Europe, Mexico, USA";
}
