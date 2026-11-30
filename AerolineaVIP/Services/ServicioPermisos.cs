//********************************************
// Servicio de Verificación de Permisos Dinámicos (según 02_guia_gestion_roles)
//********************************************
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace AerolineaVIP.Services
{
    public class ServicioPermisos
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ILogger<ServicioPermisos> _logger;

        public ServicioPermisos(
            UserManager<IdentityUser> userManager,
            RoleManager<IdentityRole> roleManager,
            ILogger<ServicioPermisos> logger)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _logger = logger;
        }

        // Valida en tiempo real si el usuario autenticado tiene el permiso requerido en alguno de sus roles
        public async Task<bool> TienePermisoAsync(ClaimsPrincipal user, string modulo, string accion)
        {
            if (user == null || user.Identity?.IsAuthenticated != true) return false;
            if (string.IsNullOrWhiteSpace(modulo) || string.IsNullOrWhiteSpace(accion)) return false;

            // El Superusuario tiene acceso irrestricto a todas las funciones del sistema
            if (user.IsInRole("Superusuario") || string.Equals(user.Identity?.Name, "Superusuario", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            try
            {
                var usuario = await _userManager.GetUserAsync(user);
                if (usuario == null) return false;

                var roles = await _userManager.GetRolesAsync(usuario);
                foreach (var rolNombre in roles)
                {
                    var rol = await _roleManager.FindByNameAsync(rolNombre);
                    if (rol != null)
                    {
                        var claims = await _roleManager.GetClaimsAsync(rol);
                        if (claims.Any(c => c.Type == "Permission" && c.Value == $"{modulo}.{accion}"))
                        {
                            return true;
                        }
                    }
                }
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al verificar el permiso {Modulo}.{Accion} para el usuario {User}.",
                    modulo, accion, user.Identity?.Name);
                return false;
            }
        }
    }
}
//********************************************
