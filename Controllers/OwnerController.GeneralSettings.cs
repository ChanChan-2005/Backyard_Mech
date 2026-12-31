using Backyard_Mech.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace Backyard_Mech.Controllers;

public partial class OwnerController
{
    private async Task<GeneralSettingsForm> LoadGeneralSettings()
    {
        var row = await _dbContext.GarageSettings.AsNoTracking().SingleAsync(x => x.Id == 1);
        var form = JsonSerializer.Deserialize<GeneralSettingsForm>(row.ValuesJson) ?? new();
        form.Expected = row.Revision.ToString();
        form.HasLogo = row.Logo is { Length: > 0 };
        form.CanEdit = await _permissionService.HasPermissionAsync(HttpContext.Session.GetString("UserRole"), "Settings", "Edit");
        return form;
    }

    public async Task<IActionResult> SettingsLogo()
    {
        var row = await _dbContext.GarageSettings.AsNoTracking().SingleAsync(x => x.Id == 1);
        if (row.Logo is not { Length: > 0 } || row.LogoContentType is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = "private, no-cache";
        return File(row.Logo, row.LogoContentType);
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> SaveGeneralSettings(GeneralSettingsForm form)
    {
        var row = await _dbContext.GarageSettings.SingleAsync(x => x.Id == 1);
        form.HasLogo = row.Logo is { Length: > 0 };
        form.CanEdit = true; // The action filter enforces Settings/Edit before entry.
        if (!Guid.TryParse(form.Expected, out var revision) || revision != row.Revision)
            ModelState.AddModelError("", "Settings changed since you opened this page. Reload before saving.");
        byte[]? logo = null;
        string? logoType = null;
        if (form.LogoUpload is { Length: > 0 } upload)
        {
            if (upload.Length > 5 * 1024 * 1024)
                ModelState.AddModelError(nameof(form.LogoUpload), "Choose a PNG or JPG image up to 5 MB.");
            else if (!OperatingSystem.IsWindows())
                ModelState.AddModelError(nameof(form.LogoUpload), "Logo image processing is available on the Windows host only.");
            else
            {
                try
                {
                    using var input = new MemoryStream();
                    await upload.CopyToAsync(input);
                    if (!TryNormalizeLogo(input.ToArray(), out logo, out logoType, out var logoError))
                    {
                        logo = null;
                        logoType = null;
                        ModelState.AddModelError(nameof(form.LogoUpload), logoError!);
                    }
                }
                catch (IOException)
                {
                    ModelState.AddModelError(nameof(form.LogoUpload), "The image could not be read. Choose a valid PNG or JPG image.");
                }
            }
        }
        if (!ModelState.IsValid) return View("Settings", form);
        row.ValuesJson = JsonSerializer.Serialize<GeneralSettingsValues>(form);
        if (logo is not null) { row.Logo = logo; row.LogoContentType = logoType; }
        row.Revision = Guid.NewGuid();
        WorkflowAudit("GarageSettings", 1, "Update general settings", new { form.GarageName, LogoUpdated = logo is not null });
        try { await _dbContext.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError("", "Settings changed while saving. Reload before trying again.");
            return View("Settings", form);
        }
        TempData["OwnerMessage"] = "General settings saved.";
        TempData["OwnerMessageTone"] = "success";
        return RedirectToAction(nameof(Settings));
    }

    [SupportedOSPlatform("windows")]
    private static bool TryNormalizeLogo(byte[] bytes, out byte[]? normalizedBytes, out string? contentType, out string? error)
    {
        normalizedBytes = null;
        contentType = null;
        error = "The image is incomplete or invalid. Choose a valid PNG or JPG image.";
        try
        {
            using var input = new MemoryStream(bytes, writable: false);
            using var decoded = Image.FromStream(input, useEmbeddedColorManagement: false, validateImageData: true);
            var isPng = decoded.RawFormat.Guid == ImageFormat.Png.Guid;
            var isJpeg = decoded.RawFormat.Guid == ImageFormat.Jpeg.Guid;
            if ((!isPng && !isJpeg) || decoded.Width is < 1 or > 10000 || decoded.Height is < 1 or > 10000 ||
                (long)decoded.Width * decoded.Height > 20_000_000)
            {
                error = "Choose a valid PNG or JPG image no larger than 10,000 x 10,000 pixels.";
                return false;
            }

            using var image = new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(image))
                graphics.DrawImage(decoded, 0, 0, decoded.Width, decoded.Height);
            using var encoded = new MemoryStream();
            if (isPng)
            {
                image.Save(encoded, ImageFormat.Png);
                contentType = "image/png";
            }
            else
            {
                image.Save(encoded, ImageFormat.Jpeg);
                contentType = "image/jpeg";
            }
            if (encoded.Length > 5 * 1024 * 1024)
            {
                error = "The processed logo is larger than 5 MB.";
                contentType = null;
                return false;
            }
            normalizedBytes = encoded.ToArray();
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or ExternalException or OutOfMemoryException)
        {
            return false;
        }
    }
}
