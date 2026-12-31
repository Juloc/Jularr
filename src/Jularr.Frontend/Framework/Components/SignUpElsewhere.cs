namespace Jularr.Frontend.Framework
{
    // With base as the one sign-in the old module of the sign-up switches nothing: the pages with the module switches say where sign-up is set instead,
    // and keep the module's row as it is.
    public static class SignUpElsewhere
    {
        public const string Module = "Registration";

        public static IUiComponent Note() => new P(new Text("settings.signup"), new ValueText(" "), new A(new Text("settings.signup.installation")).Attribute("href", "/settings/installation"));
    }
}
