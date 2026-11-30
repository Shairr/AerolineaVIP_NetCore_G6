//********************************************
// Scripts globales de Aerolínea VIP
//********************************************
document.addEventListener("DOMContentLoaded", function () {
    var alerts = document.querySelectorAll(".alert-auto-dismiss");
    alerts.forEach(function (alerta) {
        setTimeout(function () {
            var btn = alerta.querySelector(".btn-close");
            if (btn) {
                btn.click();
            }
        }, 6000);
    });
});
//********************************************
