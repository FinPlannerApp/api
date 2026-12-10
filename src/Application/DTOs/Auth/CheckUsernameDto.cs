namespace Application.DTOs.Auth;

public class CheckUsernameDto
{
    public string Username { get; set; } = string.Empty;
    public string? CaptchaToken { get; set; }
}
