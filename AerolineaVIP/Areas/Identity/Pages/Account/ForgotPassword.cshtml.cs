//********************************************
// Pantalla 4: Recuperación de Acceso (RF-004)
//********************************************
#nullable disable
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AerolineaVIP.Areas.Identity.Pages.Account
{
    public class ForgotPasswordModel : PageModel
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<ForgotPasswordModel> _logger;

        public ForgotPasswordModel(UserManager<IdentityUser> userManager, ILogger<ForgotPasswordModel> logger)
        {
            _userManager = userManager;
            _logger = logger;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        public class InputModel
        {
            [Required(ErrorMessage = "Ingrese su correo electrónico o nombre de usuario.")]
            [Display(Name = "Correo electrónico o usuario")]
            public string Identificador { get; set; }
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (ModelState.IsValid)
            {
                try
                {
                    var valor = Input.Identificador.Trim();
                    var user = await _userManager.FindByEmailAsync(valor)
                               ?? await _userManager.FindByNameAsync(valor);

                    if (user != null)
                    {
                        _logger.LogInformation("Solicitud de recuperación registrada para el usuario {User}.", user.UserName);
                    }

                    // Por seguridad (RF-004 / RT-08), nunca revelar si la cuenta existe o no
                    return RedirectToPage("./ForgotPasswordConfirmation");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error al procesar la solicitud de recuperación de contraseña.");
                    ModelState.AddModelError(string.Empty, "No se pudo procesar la solicitud. Intente nuevamente.");
                }
            }

            return Page();
        }
    }
}
//********************************************
