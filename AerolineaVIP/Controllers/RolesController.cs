//********************************************
// Controlador de Gestión de Roles (MOD-11 — según 02_guia_gestion_roles)
//********************************************
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AerolineaVIP.Controllers
{
    [Authorize(Roles = "Superusuario")]
    public class RolesController : Controller
    {
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<RolesController> _logger;

        private static readonly HashSet<string> _rolesProtegidos = new(StringComparer.OrdinalIgnoreCase)
        {
            "Superusuario",
            "Administrador",
            "Counter",
            "Pasajero"
        };

        public RolesController(
            RoleManager<IdentityRole> roleManager,
            UserManager<IdentityUser> userManager,
            ILogger<RolesController> logger)
        {
            _roleManager = roleManager;
            _userManager = userManager;
            _logger = logger;
        }

        public async Task<IActionResult> Index()
        {
            try
            {
                var roles = await _roleManager.Roles.OrderBy(r => r.Name).ToListAsync();
                var usuariosPorRol = new Dictionary<string, int>();

                foreach (var rol in roles)
                {
                    var miembros = await _userManager.GetUsersInRoleAsync(rol.Name!);
                    usuariosPorRol[rol.Id] = miembros.Count;
                }

                ViewBag.UsuariosPorRol = usuariosPorRol;
                return View(roles);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener la lista de roles.");
                TempData["Error"] = "No se pudo cargar la lista de roles. Intente nuevamente.";
                ViewBag.UsuariosPorRol = new Dictionary<string, int>();
                return View(new List<IdentityRole>());
            }
        }

        public IActionResult Create()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(string roleName)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                ModelState.AddModelError("", "El nombre del rol es obligatorio.");
                return View();
            }

            try
            {
                var nombreLimpio = roleName.Trim();
                if (await _roleManager.RoleExistsAsync(nombreLimpio))
                {
                    ModelState.AddModelError("", $"El rol '{nombreLimpio}' ya existe.");
                    return View();
                }

                var resultado = await _roleManager.CreateAsync(new IdentityRole(nombreLimpio));
                if (resultado.Succeeded)
                {
                    TempData["Exito"] = $"El rol '{nombreLimpio}' fue creado correctamente.";
                    return RedirectToAction(nameof(Index));
                }

                foreach (var error in resultado.Errors)
                {
                    ModelState.AddModelError("", error.Description);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al crear el rol {RoleName}.", roleName);
                ModelState.AddModelError("", "Ocurrió un error inesperado al crear el rol.");
            }

            return View();
        }

        public async Task<IActionResult> Edit(string id)
        {
            if (string.IsNullOrEmpty(id)) return NotFound();

            try
            {
                var role = await _roleManager.FindByIdAsync(id);
                if (role == null) return NotFound();

                if (!string.IsNullOrEmpty(role.Name) && _rolesProtegidos.Contains(role.Name))
                {
                    TempData["Error"] = $"El rol '{role.Name}' es un rol del sistema y no se puede editar.";
                    return RedirectToAction(nameof(Index));
                }

                return View(role);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al buscar el rol {RoleId} para edición.", id);
                TempData["Error"] = "No se pudo cargar el rol seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, string roleName)
        {
            if (string.IsNullOrEmpty(id)) return NotFound();

            IdentityRole? role = null;
            try
            {
                role = await _roleManager.FindByIdAsync(id);
                if (role == null) return NotFound();

                if (!string.IsNullOrEmpty(role.Name) && _rolesProtegidos.Contains(role.Name))
                {
                    TempData["Error"] = $"El rol '{role.Name}' es un rol del sistema y no se puede modificar.";
                    return RedirectToAction(nameof(Index));
                }

                if (string.IsNullOrWhiteSpace(roleName))
                {
                    ModelState.AddModelError("", "El nombre del rol no puede quedar vacío.");
                    return View(role);
                }

                var nombreLimpio = roleName.Trim();
                if (!string.Equals(role.Name, nombreLimpio, StringComparison.OrdinalIgnoreCase) &&
                    await _roleManager.RoleExistsAsync(nombreLimpio))
                {
                    ModelState.AddModelError("", $"Ya existe otro rol con el nombre '{nombreLimpio}'.");
                    return View(role);
                }

                role.Name = nombreLimpio;
                var resultado = await _roleManager.UpdateAsync(role);
                if (resultado.Succeeded)
                {
                    TempData["Exito"] = $"El rol fue actualizado a '{nombreLimpio}'.";
                    return RedirectToAction(nameof(Index));
                }

                foreach (var error in resultado.Errors)
                {
                    ModelState.AddModelError("", error.Description);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al actualizar el rol {RoleId}.", id);
                ModelState.AddModelError("", "Ocurrió un error inesperado al actualizar el rol.");
            }

            return View(role ?? new IdentityRole { Id = id, Name = roleName });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                TempData["Error"] = "Identificador de rol inválido.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                var role = await _roleManager.FindByIdAsync(id);
                if (role == null)
                {
                    TempData["Error"] = "El rol que intenta eliminar no existe.";
                    return RedirectToAction(nameof(Index));
                }

                if (!string.IsNullOrEmpty(role.Name) && _rolesProtegidos.Contains(role.Name))
                {
                    TempData["Error"] = $"El rol '{role.Name}' es un rol del sistema y no se puede eliminar.";
                    return RedirectToAction(nameof(Index));
                }

                // Regla MOD-11: un rol no puede eliminarse si tiene usuarios activos asignados
                var usuariosConRol = await _userManager.GetUsersInRoleAsync(role.Name!);
                if (usuariosConRol.Count > 0)
                {
                    TempData["Error"] = $"No se puede eliminar el rol '{role.Name}' porque tiene {usuariosConRol.Count} usuario(s) asignado(s).";
                    return RedirectToAction(nameof(Index));
                }

                var resultado = await _roleManager.DeleteAsync(role);
                if (resultado.Succeeded)
                {
                    TempData["Exito"] = $"El rol '{role.Name}' fue eliminado correctamente.";
                }
                else
                {
                    TempData["Error"] = "No se pudo eliminar el rol: " + string.Join(", ", resultado.Errors.Select(e => e.Description));
                }
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Error de integridad al eliminar el rol {RoleId}.", id);
                TempData["Error"] = "No se puede eliminar el rol porque tiene usuarios o permisos asociados.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al eliminar el rol {RoleId}.", id);
                TempData["Error"] = "Ocurrió un error inesperado al eliminar el rol.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
//********************************************
