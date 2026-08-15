using System;
using System.Threading.Tasks;
using Azure;
using Azure.Communication.Email;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;

namespace Microsoft.eShopWeb.Infrastructure.Services
{
    public class AzureCommunicationEmailSender : IEmailSender
    {
        private readonly EmailClient _emailClient;
        private readonly string _senderAddress;

        public AzureCommunicationEmailSender(IConfiguration configuration)
        {
            string endpoint = configuration["AzureCommunicationEmail:EndpointUrl"] ?? string.Empty;
            _senderAddress = configuration["AzureCommunicationEmail:SenderAddress"] ?? string.Empty;

            if (string.IsNullOrEmpty(endpoint))
            {
                // keep _emailClient null-like behavior guarded; constructors should not throw to allow compilation in non-configured environments
                _emailClient = null!;
            }
            else
            {
                _emailClient = new EmailClient(new Uri(endpoint), new DefaultAzureCredential());
            }
        }

        public async Task SendEmailAsync(string email, string subject, string message)
        {
            if (_emailClient == null || string.IsNullOrEmpty(_senderAddress))
            {
                // Fallback: no-op to preserve existing behavior (previous implementation logged only)
                return;
            }

            var htmlContent = message ?? string.Empty;

            EmailSendOperation operation = await _emailClient.SendAsync(
                Azure.WaitUntil.Completed,
                _senderAddress,
                email,
                subject,
                htmlContent);

            // Optionally inspect operation.Value.Status for logging, omitted to keep implementation minimal.
        }
    }
}
