namespace Application.DTOs.Auth;

public class CheckEmailDto
{
    public string Email { get; set; } = string.Empty;
    public string? CaptchaToken { get; set; }
}
