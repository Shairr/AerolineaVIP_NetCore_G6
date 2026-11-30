//********************************************
// Pantalla 3: Registro público de usuarios con selección segura de rol
// (Solo permite rol Pasajero; bloquea Administrador y Superusuario en el servidor)
//********************************************
#nullable disable
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AerolineaVIP.Areas.Identity.Pages.Account
{
    public class RegisterModel : PageModel
    {
        private readonly SignInManager<IdentityUser> _signInManager;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly IUserStore<IdentityUser> _userStore;
        private readonly IUserEmailStore<IdentityUser> _emailStore;
        private readonly ILogger<RegisterModel> _logger;

        // Roles permitidos en el registro público (bloquea Administrador, Superusuario y Counter)
        private static readonly HashSet<string> _rolesPublicosPermitidos = new(StringComparer.OrdinalIgnoreCase)
        {
            "Pasajero"
        };

        public RegisterModel(
            UserManager<IdentityUser> userManager,
            RoleManager<IdentityRole> roleManager,
            IUserStore<IdentityUser> userStore,
            SignInManager<IdentityUser> signInManager,
            ILogger<RegisterModel> logger)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _userStore = userStore;
            _emailStore = GetEmailStore();
            _signInManager = signInManager;
            _logger = logger;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        public string ReturnUrl { get; set; }
        public IList<AuthenticationScheme> ExternalLogins { get; set; }

        public class InputModel
        {
            //********************************************
            [Required(ErrorMessage = "El nombre de usuario es obligatorio.")]
            [StringLength(50, MinimumLength = 3, ErrorMessage = "El usuario debe tener entre 3 y 50 caracteres.")]
            [Display(Name = "Usuario")]
            public string UserName { get; set; }

            [Required(ErrorMessage = "El correo electrónico es obligatorio.")]
            [EmailAddress(ErrorMessage = "Ingrese un correo electrónico válido.")]
            [Display(Name = "Correo electrónico")]
            public string Email { get; set; }

            [Required(ErrorMessage = "La contraseña es obligatoria.")]
            [StringLength(100, ErrorMessage = "La contraseña debe tener al menos {2} caracteres.", MinimumLength = 3)]
            [DataType(DataType.Password)]
            [Display(Name = "Contraseña")]
            public string Password { get; set; }

            [DataType(DataType.Password)]
            [Display(Name = "Confirmar contraseña")]
            [Compare("Password", ErrorMessage = "La contraseña y su confirmación no coinciden.")]
            public string ConfirmPassword { get; set; }

            [Display(Name = "Rol de cuenta")]
            public string Rol { get; set; } = "Pasajero";

            [Display(Name = "Acepto los términos y política de privacidad")]
            public bool AceptaPrivacidad { get; set; } = true;
            //********************************************
        }

        public async Task OnGetAsync(string returnUrl = null)
        {
            ReturnUrl = returnUrl;
            ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
        }

        public async Task<IActionResult> OnPostAsync(string returnUrl = null)
        {
            returnUrl ??= Url.Content("~/");
            ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

            //********************************************
            // Validación de seguridad en servidor: el registro público asigna siempre Pasajero
            // e impide cualquier intento manipulado de autoasignar roles elevados
            var rolSolicitado = string.IsNullOrWhiteSpace(Input?.Rol) ? "Pasajero" : Input.Rol.Trim();
            if (!_rolesPublicosPermitidos.Contains(rolSolicitado))
            {
                ModelState.AddModelError(string.Empty, "El registro público solo permite crear cuentas con rol Pasajero. Los privilegios elevados solo son asignados por el Superusuario.");
                return Page();
            }

            // Validación de consentimiento de privacidad en servidor (evita conflicto de jQuery Validate con [Range] en checkboxes)
            if (Input == null || !Input.AceptaPrivacidad)
            {
                ModelState.AddModelError("Input.AceptaPrivacidad", "Debe aceptar los términos y la política de privacidad académica (DP-15).");
            }
            //********************************************

            if (ModelState.IsValid)
            {
                try
                {
                    var existente = await _userManager.FindByNameAsync(Input.UserName.Trim());
                    if (existente != null)
                    {
                        ModelState.AddModelError("Input.UserName", "El nombre de usuario ya está registrado.");
                        return Page();
                    }

                    var user = CreateUser();
                    await _userStore.SetUserNameAsync(user, Input.UserName.Trim(), CancellationToken.None);
                    await _emailStore.SetEmailAsync(user, Input.Email.Trim(), CancellationToken.None);
                    user.EmailConfirmed = true;

                    var result = await _userManager.CreateAsync(user, Input.Password);
                    if (result.Succeeded)
                    {
                        if (!await _roleManager.RoleExistsAsync("Pasajero"))
                        {
                            await _roleManager.CreateAsync(new IdentityRole("Pasajero"));
                        }

                        await _userManager.AddToRoleAsync(user, "Pasajero");
                        _logger.LogInformation("Nuevo pasajero registrado: {User}.", user.UserName);

                        await _signInManager.SignInAsync(user, isPersistent: false);
                        return LocalRedirect(returnUrl);
                    }

                    foreach (var error in result.Errors)
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error inesperado al registrar usuario.");
                    ModelState.AddModelError(string.Empty, "Ocurrió un error al crear la cuenta. Intente nuevamente.");
                }
            }

            return Page();
        }

        private IdentityUser CreateUser()
        {
            return Activator.CreateInstance<IdentityUser>();
        }

        private IUserEmailStore<IdentityUser> GetEmailStore()
        {
            if (!_userManager.SupportsUserEmail)
            {
                throw new NotSupportedException("El almacén de usuarios requiere soporte de correo electrónico.");
            }
            return (IUserEmailStore<IdentityUser>)_userStore;
        }
    }
}
//********************************************
