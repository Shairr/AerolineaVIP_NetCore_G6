//********************************************
// MOD-13: Login Federado (Microsoft Entra ID) con asignación automática de rol Pasajero
//********************************************
#nullable disable
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AerolineaVIP.Areas.Identity.Pages.Account
{
    [AllowAnonymous]
    public class ExternalLoginModel : PageModel
    {
        private readonly SignInManager<IdentityUser> _signInManager;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly IUserStore<IdentityUser> _userStore;
        private readonly IUserEmailStore<IdentityUser> _emailStore;
        private readonly ILogger<ExternalLoginModel> _logger;

        public ExternalLoginModel(
            SignInManager<IdentityUser> signInManager,
            UserManager<IdentityUser> userManager,
            RoleManager<IdentityRole> roleManager,
            IUserStore<IdentityUser> userStore,
            ILogger<ExternalLoginModel> logger)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _roleManager = roleManager;
            _userStore = userStore;
            _emailStore = GetEmailStore();
            _logger = logger;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        public string ProviderDisplayName { get; set; }
        public string ReturnUrl { get; set; }

        [TempData]
        public string ErrorMessage { get; set; }

        public class InputModel
        {
            [Required(ErrorMessage = "El correo electrónico es obligatorio.")]
            [EmailAddress(ErrorMessage = "Ingrese un correo electrónico válido.")]
            public string Email { get; set; }
        }

        public IActionResult OnGet() => RedirectToPage("./Login");

        public IActionResult OnPost(string provider, string returnUrl = null)
        {
            var redirectUrl = Url.Page("./ExternalLogin", pageHandler: "Callback", values: new { returnUrl });
            var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
            return new ChallengeResult(provider, properties);
        }

        public async Task<IActionResult> OnGetCallbackAsync(string returnUrl = null, string remoteError = null)
        {
            returnUrl ??= Url.Content("~/");
            if (remoteError != null)
            {
                ErrorMessage = $"Error del proveedor externo: {remoteError}";
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }

            try
            {
                var info = await _signInManager.GetExternalLoginInfoAsync();
                if (info == null)
                {
                    ErrorMessage = "No se pudo cargar la información del proveedor externo.";
                    return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
                }

                var result = await _signInManager.ExternalLoginSignInAsync(
                    info.LoginProvider,
                    info.ProviderKey,
                    isPersistent: false,
                    bypassTwoFactor: true);

                if (result.Succeeded)
                {
                    _logger.LogInformation("{Name} inició sesión mediante {LoginProvider}.",
                        info.Principal.Identity?.Name, info.LoginProvider);
                    return LocalRedirect(returnUrl);
                }

                if (result.IsLockedOut)
                {
                    ErrorMessage = "La cuenta externa se encuentra bloqueada temporalmente.";
                    return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
                }

                ReturnUrl = returnUrl;
                ProviderDisplayName = info.ProviderDisplayName;
                if (info.Principal.HasClaim(c => c.Type == ClaimTypes.Email))
                {
                    Input = new InputModel
                    {
                        Email = info.Principal.FindFirstValue(ClaimTypes.Email)
                    };
                }
                return Page();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error en el callback de autenticación federada.");
                ErrorMessage = "Ocurrió un error al procesar la autenticación externa.";
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }
        }

        public async Task<IActionResult> OnPostConfirmationAsync(string returnUrl = null)
        {
            returnUrl ??= Url.Content("~/");
            var info = await _signInManager.GetExternalLoginInfoAsync();
            if (info == null)
            {
                ErrorMessage = "No se pudo confirmar la información del proveedor externo.";
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }

            if (ModelState.IsValid)
            {
                try
                {
                    // Vincular si ya existe cuenta local con el mismo correo o crear cuenta nueva con rol Pasajero
                    var user = await _userManager.FindByEmailAsync(Input.Email.Trim());
                    bool esNuevo = user == null;

                    if (esNuevo)
                    {
                        user = Activator.CreateInstance<IdentityUser>();
                        await _userStore.SetUserNameAsync(user, Input.Email.Trim(), CancellationToken.None);
                        await _emailStore.SetEmailAsync(user, Input.Email.Trim(), CancellationToken.None);
                        user.EmailConfirmed = true;

                        var createResult = await _userManager.CreateAsync(user);
                        if (!createResult.Succeeded)
                        {
                            foreach (var error in createResult.Errors)
                                ModelState.AddModelError(string.Empty, error.Description);
                            ProviderDisplayName = info.ProviderDisplayName;
                            ReturnUrl = returnUrl;
                            return Page();
                        }

                        if (!await _roleManager.RoleExistsAsync("Pasajero"))
                        {
                            await _roleManager.CreateAsync(new IdentityRole("Pasajero"));
                        }
                        await _userManager.AddToRoleAsync(user, "Pasajero");
                    }

                    var addLoginResult = await _userManager.AddLoginAsync(user, info);
                    if (addLoginResult.Succeeded)
                    {
                        _logger.LogInformation("Cuenta vinculada con proveedor externo {Provider} para {Email}.",
                            info.LoginProvider, Input.Email);

                        await _signInManager.SignInAsync(user, isPersistent: false, info.LoginProvider);
                        return LocalRedirect(returnUrl);
                    }

                    foreach (var error in addLoginResult.Errors)
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error al confirmar cuenta externa.");
                    ModelState.AddModelError(string.Empty, "Ocurrió un error al vincular la cuenta externa.");
                }
            }

            ProviderDisplayName = info.ProviderDisplayName;
            ReturnUrl = returnUrl;
            return Page();
        }

        private IUserEmailStore<IdentityUser> GetEmailStore()
        {
            if (!_userManager.SupportsUserEmail)
            {
                throw new NotSupportedException("El almacén de usuarios requiere soporte de correo.");
            }
            return (IUserEmailStore<IdentityUser>)_userStore;
        }
    }
}
//********************************************
