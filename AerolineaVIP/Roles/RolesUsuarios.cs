//********************************************
// Generación y asignación inicial de roles, usuarios y permisos (Core_AerolineaVipIdentity)
//********************************************
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AerolineaVIP.Roles
{
    public class RolesUsuarios
    {
        public static readonly string[] RolesSistema = { "Superusuario", "Administrador", "Counter", "Pasajero" };

        public static async Task InitializeRoles(IServiceProvider serviceProvider)
        {
            var logger = serviceProvider.GetService<ILogger<RolesUsuarios>>();

            try
            {
                var roleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();
                var userManager = serviceProvider.GetRequiredService<UserManager<IdentityUser>>();

                // 1. Creación de los 4 roles oficiales del sistema
                foreach (var roleName in RolesSistema)
                {
                    if (!await roleManager.RoleExistsAsync(roleName))
                    {
                        var roleResult = await roleManager.CreateAsync(new IdentityRole(roleName));
                        if (!roleResult.Succeeded)
                        {
                            logger?.LogWarning("No se pudo crear el rol {Role}: {Errors}",
                                roleName, string.Join(", ", roleResult.Errors.Select(e => e.Description)));
                        }
                    }
                }

                // 2. Permisos iniciales por rol en AspNetRoleClaims (solo si el rol aún no tiene claims configurados)
                await InicializarPermisosRolAsync(roleManager, "Administrador", new[]
                {
                    "Dashboard.Ver",
                    "Reportes.Ver",
                    "Vuelos.Ver", "Vuelos.Crear", "Vuelos.Actualizar", "Vuelos.Eliminar",
                    "Aeronaves.Ver", "Aeronaves.Crear", "Aeronaves.Actualizar", "Aeronaves.Eliminar",
                    "Pasajeros.Ver", "Pasajeros.Crear", "Pasajeros.Actualizar", "Pasajeros.Eliminar",
                    "Rutas.Ver", "Rutas.Crear", "Rutas.Actualizar", "Rutas.Eliminar",
                    "Aeropuertos.Ver", "Aeropuertos.Crear", "Aeropuertos.Actualizar", "Aeropuertos.Eliminar",
                    "Itinerarios.Ver", "Itinerarios.Crear", "Itinerarios.Actualizar", "Itinerarios.Eliminar",
                    "Reservas.Ver", "Reservas.Crear", "Reservas.Actualizar", "Reservas.Eliminar"
                }, logger);

                await InicializarPermisosRolAsync(roleManager, "Counter", new[]
                {
                    "Vuelos.Ver",
                    "Pasajeros.Ver", "Pasajeros.Crear", "Pasajeros.Actualizar",
                    "Reservas.Ver", "Reservas.Crear", "Reservas.Actualizar"
                }, logger);

                // 3. Usuarios semilla iniciales (uno por perfil oficial)
                var users = new[]
                {
                    new { Username = "Superusuario", Email = "super@aerolineavip.com", Password = "123", Roles = new[] { "Superusuario" } },
                    new { Username = "Administrador", Email = "admin@aerolineavip.com", Password = "123", Roles = new[] { "Administrador" } },
                    new { Username = "Counter", Email = "counter@aerolineavip.com", Password = "123", Roles = new[] { "Counter" } },
                    new { Username = "Pasajero", Email = "pasajero@aerolineavip.com", Password = "123", Roles = new[] { "Pasajero" } }
                };

                foreach (var userInfo in users)
                {
                    var user = await userManager.FindByNameAsync(userInfo.Username);

                    if (user == null)
                    {
                        user = new IdentityUser
                        {
                            UserName = userInfo.Username,
                            Email = userInfo.Email,
                            EmailConfirmed = true
                        };

                        var result = await userManager.CreateAsync(user, userInfo.Password);
                        if (result.Succeeded)
                        {
                            foreach (var role in userInfo.Roles)
                            {
                                var addRoleResult = await userManager.AddToRoleAsync(user, role);
                                if (!addRoleResult.Succeeded)
                                {
                                    logger?.LogWarning("No se pudo asignar el rol {Role} al usuario {User}.", role, userInfo.Username);
                                }
                            }
                        }
                        else
                        {
                            logger?.LogWarning("No se pudo crear el usuario {User}: {Errors}",
                                userInfo.Username, string.Join(", ", result.Errors.Select(e => e.Description)));
                        }
                    }
                    else
                    {
                        foreach (var role in userInfo.Roles)
                        {
                            if (!await userManager.IsInRoleAsync(user, role))
                            {
                                await userManager.AddToRoleAsync(user, role);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Error inesperado durante la inicialización de roles y usuarios semilla.");
            }
        }

        private static async Task InicializarPermisosRolAsync(
            RoleManager<IdentityRole> roleManager,
            string rolNombre,
            string[] permisosIniciales,
            ILogger<RolesUsuarios>? logger)
        {
            var rol = await roleManager.FindByNameAsync(rolNombre);
            if (rol == null) return;

            var claimsExistentes = await roleManager.GetClaimsAsync(rol);
            if (claimsExistentes.Any(c => c.Type == "Permission"))
            {
                // Si ya tiene permisos configurados, respetar la configuración personalizada
                return;
            }

            foreach (var permiso in permisosIniciales)
            {
                var res = await roleManager.AddClaimAsync(rol, new Claim("Permission", permiso));
                if (!res.Succeeded)
                {
                    logger?.LogWarning("No se pudo registrar el permiso inicial {Permiso} para el rol {Rol}.", permiso, rolNombre);
                }
            }
        }
    }
}
//********************************************
