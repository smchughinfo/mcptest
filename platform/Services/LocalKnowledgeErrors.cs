namespace Platform.Services;

/// <summary>Stable error codes of the local-knowledge tools, next to the shared ones in <see cref="Intake.Request.RequestErrors"/>. Never reworded.</summary>
public static class LocalKnowledgeErrors
{
    public const string InvalidDate = "INVALID_DATE";
    public const string InvalidKeyword = "INVALID_KEYWORD";
    public const string MonthRequired = "MONTH_REQUIRED";
    public const string InvalidNumber = "INVALID_NUMBER";
}
