//********************************************
// Pantalla 2: Login con Nombre de Usuario y Contraseña + Login Federado Microsoft
// (Basado en INICIO-SESION-USUARIO-CONTRASENIA y LOGIN-FEDERADO-EJEMPLO)
//********************************************
#nullable disable
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AerolineaVIP.Areas.Identity.Pages.Account
{
    public class LoginModel : PageModel
    {
        private readonly SignInManager<IdentityUser> _signInManager;
        private readonly ILogger<LoginModel> _logger;

        public LoginModel(SignInManager<IdentityUser> signInManager, ILogger<LoginModel> logger)
        {
            _signInManager = signInManager;
            _logger = logger;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        public IList<AuthenticationScheme> ExternalLogins { get; set; }
        public string ReturnUrl { get; set; }

        [TempData]
        public string ErrorMessage { get; set; }

        public class InputModel
        {
            //********************************************
            [Required(ErrorMessage = "Ingrese su nombre de usuario.")]
            [Display(Name = "Usuario")]
            public string UserName { get; set; }
            //********************************************

            [Required(ErrorMessage = "Ingrese su contraseña.")]
            [DataType(DataType.Password)]
            [Display(Name = "Contraseña")]
            public string Password { get; set; }

            [Display(Name = "Recordar sesión")]
            public bool RememberMe { get; set; }
        }

        public async Task OnGetAsync(string returnUrl = null)
        {
            if (!string.IsNullOrEmpty(ErrorMessage))
            {
                ModelState.AddModelError(string.Empty, ErrorMessage);
            }

            returnUrl ??= Url.Content("~/");
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
            ReturnUrl = returnUrl;
        }

        public async Task<IActionResult> OnPostAsync(string returnUrl = null)
        {
            returnUrl ??= Url.Content("~/");
            ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

            if (ModelState.IsValid)
            {
                try
                {
                    var user = await _signInManager.UserManager.FindByNameAsync(Input.UserName);

                    if (user != null)
                    {
                        var result = await _signInManager.PasswordSignInAsync(
                            user.UserName,
                            Input.Password,
                            Input.RememberMe,
                            lockoutOnFailure: false);

                        if (result.Succeeded)
                        {
                            _logger.LogInformation("Usuario {User} inició sesión correctamente.", user.UserName);

                            // Redirección inteligente según rol cuando no hay returnUrl específico
                            if (returnUrl == Url.Content("~/") &&
                                (await _signInManager.UserManager.IsInRoleAsync(user, "Superusuario") ||
                                 await _signInManager.UserManager.IsInRoleAsync(user, "Administrador")))
                            {
                                return LocalRedirect("/Admin/Index");
                            }

                            return LocalRedirect(returnUrl);
                        }

                        if (result.IsLockedOut)
                        {
                            _logger.LogWarning("Cuenta bloqueada temporalmente: {User}.", user.UserName);
                            ModelState.AddModelError(string.Empty, "La cuenta se encuentra bloqueada temporalmente.");
                            return Page();
                        }
                    }

                    ModelState.AddModelError(string.Empty, "Credenciales inválidas. Verifique su usuario y contraseña.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error inesperado durante el inicio de sesión.");
                    ModelState.AddModelError(string.Empty, "No se pudo completar el inicio de sesión. Intente nuevamente.");
                }
            }

            return Page();
        }
    }
}
//********************************************
