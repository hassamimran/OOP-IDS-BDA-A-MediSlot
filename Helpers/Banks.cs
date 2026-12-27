namespace MediSlot.Helpers;

// Banks a patient can pay from. A logo is looked up at wwwroot/images/banks/<Code>.png
// (drop the official logo files there); until a file exists a coloured badge with the short name is shown.
public record Bank(string Code, string Name, string Short, string Color);

public static class Banks
{
    public static readonly Bank[] All =
    {
        new("abl",        "Allied Bank Limited (ABL)",                 "ABL",         "#00734a"),
        new("askari",     "Askari Bank Limited",                       "Askari",      "#00529b"),
        new("alfalah",    "Bank Alfalah Limited",                      "Alfalah",     "#d32027"),
        new("bahl",       "Bank AL Habib Limited",                     "AL Habib",    "#006a4e"),
        new("makramah",   "Bank Makramah Limited",                     "Makramah",    "#7a2e8e"),
        new("fwbl",       "First Women Bank Limited",                  "FWBL",        "#c2185b"),
        new("hbl",        "Habib Bank Limited (HBL)",                  "HBL",         "#00796b"),
        new("hmb",        "Habib Metropolitan Bank Limited",           "HMB",         "#b71c1c"),
        new("jsbank",     "JS Bank Limited",                           "JS Bank",     "#1565c0"),
        new("mcb",        "MCB Bank Limited",                          "MCB",         "#00a651"),
        new("samba",      "Samba Bank Limited",                        "Samba",       "#0d47a1"),
        new("soneri",     "Soneri Bank Limited",                       "Soneri",      "#e65100"),
        new("scb",        "Standard Chartered Bank (Pakistan) Limited","Standard Chartered", "#0473ea"),
        new("ubl",        "United Bank Limited (UBL)",                 "UBL",         "#0057b8"),
        new("albaraka",   "AlBaraka Bank (Pakistan) Limited",          "Al Baraka",   "#2e7d32"),
        new("bankislami", "BankIslami Pakistan Limited",               "BankIslami",  "#6a1b9a"),
        new("dib",        "Dubai Islamic Bank Pakistan Limited",       "DIB",         "#8d6e63"),
        new("faysal",     "Faysal Bank Limited",                       "Faysal",      "#1b5e20"),
        new("mcbislamic", "MCB Islamic Bank",                          "MCB Islamic", "#388e3c"),
        new("meezan",     "Meezan Bank Limited",                       "Meezan",      "#6a1b9a"),
        new("bop",        "Bank of Punjab",                            "BOP",         "#0277bd"),
    };

    public static Bank? Find(string? code) => All.FirstOrDefault(b => b.Code == code);
    public static Bank? FindByName(string? name) => All.FirstOrDefault(b => b.Name == name);
}
