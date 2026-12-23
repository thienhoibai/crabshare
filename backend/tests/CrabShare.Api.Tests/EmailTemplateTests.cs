using CrabShare.Api.Infrastructure.Email;

namespace CrabShare.Api.Tests;

public sealed class EmailTemplateTests
{
    [Fact]
    public void Html_mail_carries_the_crab_logo_it_refers_to()
    {
        var (html, _) = EmailTemplateRenderer.Render("Biểu quyết", EmailTone.Warning, "Biểu quyết", "Người nhận",
            "Tiêu đề", "Nội dung", "Mở trang", "https://example.test/investor/decisions");

        Assert.Contains($"cid:{EmailTemplateRenderer.LogoContentId}", html);
        using var view = SmtpEmailSender.CreateHtmlView(html);
        var logo = Assert.Single(view.LinkedResources);
        Assert.Equal(EmailTemplateRenderer.LogoContentId, logo.ContentId);
        Assert.True(logo.ContentStream.Length > 0);
    }

    [Fact]
    public void Html_without_the_logo_gets_no_attachment()
    {
        using var view = SmtpEmailSender.CreateHtmlView("<p>Chữ thường</p>");
        Assert.Empty(view.LinkedResources);
    }
}
