//********************************************
// Controlador de Gestión de Permisos por Rol (MOD-11 — AspNetRoleClaims)
//********************************************
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AerolineaVIP.Controllers
{
    [Authorize(Roles = "Superusuario")]
    public class PermisosController : Controller
    {
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ILogger<PermisosController> _logger;

        public PermisosController(RoleManager<IdentityRole> roleManager, ILogger<PermisosController> logger)
        {
            _roleManager = roleManager;
            _logger = logger;
        }

        public async Task<IActionResult> Listar()
        {
            try
            {
                var roles = await _roleManager.Roles.OrderBy(r => r.Name).ToListAsync();
                return View(roles);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al listar los roles para configurar permisos.");
                TempData["Error"] = "No se pudo cargar la lista de roles.";
                return View(new List<IdentityRole>());
            }
        }

        public async Task<IActionResult> Index(string rolId)
        {
            if (string.IsNullOrEmpty(rolId))
            {
                return RedirectToAction(nameof(Listar));
            }

            try
            {
                var rol = await _roleManager.FindByIdAsync(rolId);
                if (rol == null) return NotFound();

                var claimsExistentes = await _roleManager.GetClaimsAsync(rol);
                ViewBag.PermisosActivos = claimsExistentes
                    .Where(c => c.Type == "Permission")
                    .Select(c => c.Value)
                    .ToList();

                return View(rol);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar los permisos del rol {RolId}.", rolId);
                TempData["Error"] = "No se pudieron cargar los permisos del rol seleccionado.";
                return RedirectToAction(nameof(Listar));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Guardar(string rolId, string[]? permisosSeleccionados)
        {
            if (string.IsNullOrEmpty(rolId)) return NotFound();

            try
            {
                var rol = await _roleManager.FindByIdAsync(rolId);
                if (rol == null) return NotFound();

                var claimsActuales = await _roleManager.GetClaimsAsync(rol);
                foreach (var claim in claimsActuales.Where(c => c.Type == "Permission"))
                {
                    await _roleManager.RemoveClaimAsync(rol, claim);
                }

                if (permisosSeleccionados != null)
                {
                    foreach (var permiso in permisosSeleccionados.Where(p => !string.IsNullOrWhiteSpace(p) && p.Contains('.')).Distinct())
                    {
                        await _roleManager.AddClaimAsync(rol, new Claim("Permission", permiso));
                    }
                }

                TempData["Exito"] = $"Permisos del rol '{rol.Name}' actualizados correctamente.";
                return RedirectToAction(nameof(Listar));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al guardar los permisos del rol {RolId}.", rolId);
                TempData["Error"] = "Ocurrió un error al guardar los permisos. Intente nuevamente.";
                return RedirectToAction(nameof(Listar));
            }
        }
    }
}
//********************************************
