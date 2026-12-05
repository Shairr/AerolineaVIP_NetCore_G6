//********************************************
// Controlador de Gestión de Usuarios y Asignación de Roles (MOD-11)
//********************************************
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AerolineaVIP.Controllers
{
    [Authorize(Roles = "Superusuario,Administrador")]
    public class UsuariosController : Controller
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ILogger<UsuariosController> _logger;

        private static readonly HashSet<string> _rolesPrivilegiados = new(StringComparer.OrdinalIgnoreCase)
        {
            "Superusuario",
            "Administrador"
        };

        public UsuariosController(
            UserManager<IdentityUser> userManager,
            RoleManager<IdentityRole> roleManager,
            ILogger<UsuariosController> logger)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _logger = logger;
        }

        public async Task<IActionResult> Index()
        {
            try
            {
                var usuarios = await _userManager.Users.OrderBy(u => u.UserName).ToListAsync();
                var rolesPorUsuario = new Dictionary<string, IList<string>>();

                foreach (var user in usuarios)
                {
                    rolesPorUsuario[user.Id] = await _userManager.GetRolesAsync(user);
                }

                ViewBag.RolesPorUsuario = rolesPorUsuario;
                return View(usuarios);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar la lista de usuarios y roles.");
                TempData["Error"] = "No se pudo cargar la lista de usuarios. Intente nuevamente.";
                ViewBag.RolesPorUsuario = new Dictionary<string, IList<string>>();
                return View(new List<IdentityUser>());
            }
        }

        // Creación directa de usuario con rol asignado — restringido exclusivamente al Superusuario
        [Authorize(Roles = "Superusuario")]
        public async Task<IActionResult> Create()
        {
            try
            {
                ViewBag.RolesDisponibles = await _roleManager.Roles.OrderBy(r => r.Name).Select(r => r.Name!).ToListAsync();
                return View();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar el formulario de nuevo usuario.");
                TempData["Error"] = "No se pudo cargar el formulario de creación de usuario.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Superusuario")]
        public async Task<IActionResult> Create(string userName, string email, string password, string rolSeleccionado)
        {
            try
            {
                ViewBag.RolesDisponibles = await _roleManager.Roles.OrderBy(r => r.Name).Select(r => r.Name!).ToListAsync();

                if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                {
                    ModelState.AddModelError("", "Usuario, correo y contraseña son obligatorios.");
                    return View();
                }

                if (string.IsNullOrWhiteSpace(rolSeleccionado) || !await _roleManager.RoleExistsAsync(rolSeleccionado))
                {
                    ModelState.AddModelError("", "Seleccione un rol válido existente en el sistema.");
                    return View();
                }

                var existente = await _userManager.FindByNameAsync(userName.Trim());
                if (existente != null)
                {
                    ModelState.AddModelError("", $"Ya existe un usuario con el nombre '{userName.Trim()}'.");
                    return View();
                }

                var nuevoUsuario = new IdentityUser
                {
                    UserName = userName.Trim(),
                    Email = email.Trim(),
                    EmailConfirmed = true
                };

                var resultado = await _userManager.CreateAsync(nuevoUsuario, password);
                if (resultado.Succeeded)
                {
                    await _userManager.AddToRoleAsync(nuevoUsuario, rolSeleccionado);
                    TempData["Exito"] = $"Usuario '{nuevoUsuario.UserName}' creado con el rol '{rolSeleccionado}'.";
                    return RedirectToAction(nameof(Index));
                }

                foreach (var error in resultado.Errors)
                {
                    ModelState.AddModelError("", error.Description);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al crear el usuario {UserName}.", userName);
                ModelState.AddModelError("", "Ocurrió un error inesperado al crear el usuario.");
            }

            return View();
        }

        public async Task<IActionResult> EditarRoles(string usuarioId)
        {
            if (string.IsNullOrEmpty(usuarioId)) return NotFound();

            try
            {
                var user = await _userManager.FindByIdAsync(usuarioId);
                if (user == null) return NotFound();

                var todosLosRoles = await _roleManager.Roles.OrderBy(r => r.Name).Select(r => r.Name!).ToListAsync();
                bool esSuperusuario = User.IsInRole("Superusuario");

                ViewBag.RolesDisponibles = esSuperusuario
                    ? todosLosRoles
                    : todosLosRoles.Where(r => !_rolesPrivilegiados.Contains(r)).ToList();
                ViewBag.RolesAsignados = await _userManager.GetRolesAsync(user);
                ViewBag.EsSuperusuario = esSuperusuario;

                return View(user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar los roles del usuario {UsuarioId}.", usuarioId);
                TempData["Error"] = "No se pudieron cargar los roles del usuario seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditarRoles(string usuarioId, string[]? rolesSeleccionados)
        {
            if (string.IsNullOrEmpty(usuarioId)) return NotFound();

            try
            {
                var user = await _userManager.FindByIdAsync(usuarioId);
                if (user == null) return NotFound();

                bool esSuperusuario = User.IsInRole("Superusuario");
                var rolesActuales = await _userManager.GetRolesAsync(user);
                var nuevosRoles = (rolesSeleccionados ?? Array.Empty<string>())
                    .Where(r => !string.IsNullOrWhiteSpace(r) && !string.Equals(r, "false", StringComparison.OrdinalIgnoreCase))
                    .Distinct()
                    .ToList();

                // Seguridad en servidor: solo el Superusuario puede asignar o revocar roles elevados
                if (!esSuperusuario)
                {
                    if (nuevosRoles.Any(r => _rolesPrivilegiados.Contains(r)))
                    {
                        TempData["Error"] = "Solo el Superusuario puede asignar roles elevados (Superusuario o Administrador).";
                        return RedirectToAction(nameof(Index));
                    }

                    if (rolesActuales.Any(r => _rolesPrivilegiados.Contains(r)))
                    {
                        TempData["Error"] = "Solo el Superusuario puede modificar los roles de cuentas administrativas.";
                        return RedirectToAction(nameof(Index));
                    }
                }

                // Evitar dejar sin rol al usuario semilla Superusuario
                if (string.Equals(user.UserName, "Superusuario", StringComparison.OrdinalIgnoreCase) &&
                    !nuevosRoles.Contains("Superusuario", StringComparer.OrdinalIgnoreCase))
                {
                    TempData["Error"] = "La cuenta principal 'Superusuario' debe conservar el rol Superusuario.";
                    return RedirectToAction(nameof(Index));
                }

                if (rolesActuales.Count > 0)
                {
                    var removeResult = await _userManager.RemoveFromRolesAsync(user, rolesActuales);
                    if (!removeResult.Succeeded)
                    {
                        TempData["Error"] = "No se pudieron remover los roles actuales del usuario.";
                        return RedirectToAction(nameof(Index));
                    }
                }

                if (nuevosRoles.Count > 0)
                {
                    var addResult = await _userManager.AddToRolesAsync(user, nuevosRoles);
                    if (!addResult.Succeeded)
                    {
                        TempData["Error"] = "No se pudieron asignar algunos roles al usuario.";
                        return RedirectToAction(nameof(Index));
                    }
                }

                await _userManager.UpdateSecurityStampAsync(user);
                TempData["Exito"] = $"Roles del usuario '{user.UserName}' actualizados correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al actualizar los roles del usuario {UsuarioId}.", usuarioId);
                TempData["Error"] = "Ocurrió un error inesperado al actualizar los roles del usuario.";
                return RedirectToAction(nameof(Index));
            }
        }
    }
}
//********************************************
