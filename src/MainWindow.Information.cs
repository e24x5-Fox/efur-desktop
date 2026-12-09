using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

public partial class MainWindow
{
    private StackPanel OpenInformationPage(string title, string pageMode, bool push)
    {
        PushPage(title, push);
        mode = pageMode;
        UpdateDrawerSelection();
        StatusBar.Visibility = Visibility.Collapsed;
        var page = new StackPanel();
        var surface = new Border
        {
            Child = page, MaxWidth = 740, Margin = new Thickness(18, 10, 18, 20),
            Padding = new Thickness(12), CornerRadius = new CornerRadius(18)
        };
        surface.SetResourceReference(Border.BackgroundProperty, "Surface");
        surface.SetBinding(MinHeightProperty, new System.Windows.Data.Binding(nameof(FeedScroll.ViewportHeight))
        {
            Source = FeedScroll,
            Converter = new InformationSurfaceHeightConverter()
        });
        FeedPanel.Children.Add(surface);
        return page;
    }

    private StackPanel InformationCard(StackPanel page, string title, string? description = null)
    {
        var content = new StackPanel();
        var heading = InformationText(title, 21);
        heading.FontWeight = FontWeights.SemiBold;
        content.Children.Add(heading);
        if (description is not null)
        {
            var body = InformationText(description, 15);
            body.Margin = new Thickness(0, 7, 0, 0);
            content.Children.Add(body);
        }
        AddInformationSection(page, content);
        return content;
    }

    private static void AddInformationSection(StackPanel page, StackPanel content)
    {
        var section = new Border
        {
            Child = content, Padding = new Thickness(16),
            Margin = new Thickness(0, page.Children.Count == 0 ? 0 : 10, 0, 0),
            CornerRadius = new CornerRadius(12)
        };
        section.SetResourceReference(Border.BackgroundProperty, "Panel");
        page.Children.Add(section);
    }

    private static TextBlock InformationText(string label, double size = 14)
    {
        var text = Text(label, size);
        text.SetResourceReference(TextBlock.ForegroundProperty, "BodyText");
        return text;
    }

    private static void AddInformationIntro(StackPanel panel, string title, string description)
    {
        panel.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/paw.png")),
            Width = 48,
            Height = 48,
            Margin = new Thickness(0, 8, 0, 8)
        });
        var heading = InformationText(title, 18);
        heading.TextAlignment = TextAlignment.Center;
        panel.Children.Add(heading);
        var body = InformationText(description, 15);
        body.Margin = new Thickness(0, 6, 0, 0);
        body.TextAlignment = TextAlignment.Center;
        panel.Children.Add(body);
    }

    private Button InformationLink(string label, string target, string? icon = null, string? color = null)
    {
        var button = Button(label, () =>
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return Task.CompletedTask;
        }, "InformationButton");
        if (icon is not null && color is not null)
        {
            var linkContent = new StackPanel { Orientation = Orientation.Horizontal };
            var mark = Glyph(icon, 28, color);
            mark.Margin = new Thickness(0, 0, 8, 0);
            linkContent.Children.Add(mark);
            linkContent.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            button.Content = linkContent;
            System.Windows.Automation.AutomationProperties.SetName(button, label);
        }
        button.Margin = new Thickness(0, 8, 8, 0);
        return button;
    }

    private async Task ShowAbout(bool push)
    {
        var page = OpenInformationPage(T("Информация и поддержка", "Information and support"), "about", push);
        var introduction = InformationCard(page, T("О проекте", "About eFur"));
        AddInformationIntro(introduction, T("Добро пожаловать в eFur!", "Welcome to eFur!"),
            T("Делитесь творчеством и общайтесь с фурри-сообществом.", "Share your art and connect with the furry community."));

        var stats = InformationCard(page, T("Статистика", "Statistics"));
        var community = InformationCard(page, T("Сообщество", "Community"),
            T("Общайтесь с участниками и командой eFur.", "Meet other members and the eFur team."));
        var communityLinks = new WrapPanel();
        communityLinks.Children.Add(InformationLink("Discord", "https://discord.gg/nDPjuAwAAg", "discord", "#5865F2"));
        communityLinks.Children.Add(InformationLink("Telegram", "https://t.me/+WXp6s6FDCA05ZTg0", "telegram", "#26A5E4"));
        community.Children.Add(communityLinks);

        var feedback = InformationCard(page, T("Обратная связь", "Feedback"),
            T("Отправьте команде eFur отзыв или предложение.", "Send feedback or suggestions to the eFur team."));
        feedback.Children.Add(InformationLink("feedback@efurry.net", "mailto:feedback@efurry.net"));

        var translation = InformationCard(page, T("Перевод", "Translation"),
            T("Помогите перевести eFur на другие языки.", "Help translate eFur into other languages."));
        translation.Children.Add(InformationLink(T("Портал переводов", "Translation portal"), "https://translate.efurry.net/"));

        var contributors = InformationCard(page, T("Авторы", "Contributors"));
        var support = InformationCard(page, T("Поддержка", "Support"),
            T("Напишите в поддержку или откройте профиль модератора, чтобы связаться с ним.", "Email support or open a moderator’s profile to contact them."));
        support.Children.Add(InformationLink("support@efurry.net", "mailto:support@efurry.net"));
        var moderatorsHeading = InformationText(T("Модераторы", "Moderators"), 18);
        moderatorsHeading.Margin = new Thickness(0, 16, 0, 0);
        support.Children.Add(moderatorsHeading);
        var moderators = new StackPanel();
        support.Children.Add(moderators);

        var client = InformationCard(page, T("Клиент для Windows", "Windows client"),
            T("eFur для Windows · неофициальный клиент", "eFur for Windows · unofficial client") +
            $" · {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}");
        var legal = new WrapPanel();
        legal.Children.Add(InformationLink(T("Условия обслуживания", "Terms of service"), "https://efurry.net/r/terms"));
        legal.Children.Add(InformationLink(T("Политика конфиденциальности", "Privacy policy"), "https://efurry.net/r/privacy"));
        client.Children.Add(legal);

        await Task.WhenAll(
            LoadInformation("getStats", stats, RenderProjectStats),
            LoadInformation("getAbout", contributors, (panel, data) => RenderProjectPeople(panel, data["c"]), moderators));
    }

    private async Task LoadInformation(string endpoint, StackPanel target, Action<StackPanel, JsonObject> render,
        StackPanel? moderators = null)
    {
        var status = InformationText(T("Загрузка…", "Loading…"));
        target.Children.Add(status);
        var result = await ReadInformation(endpoint);
        if (lifetime.IsCancellationRequested) return;
        if (result is not JsonObject data)
        {
            status.Text = T("Данные недоступны. Нажмите F5, чтобы повторить.", "Data unavailable. Press F5 to retry.");
            if (moderators is not null) moderators.Children.Add(InformationText(status.Text));
            return;
        }

        target.Children.Remove(status);
        render(target, data);
        if (moderators is not null) RenderProjectPeople(moderators, data["m"]);
    }

    private async Task<JsonNode?> ReadInformation(string endpoint)
    {
        try
        {
            return await Api.Cloud(endpoint, cancellationToken: lifetime.Token);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or OperationCanceledException)
        {
            return null;
        }
    }

    private void RenderProjectStats(StackPanel panel, JsonObject data)
    {
        var metrics = new (string Key, string Label)[]
        {
            ("b", T("Пользователи", "Users")), ("c", T("Посты", "Posts")),
            ("d", T("Комментарии", "Comments")), ("h", T("Сообщения", "Messages")),
            ("g", T("Фурсоны", "Fursonas")), ("i", T("Файлы", "Files")),
            ("j", T("Объём файлов", "Stored data")), ("e", T("Месяцы премиума", "Premium months")),
            ("f", T("Повышения уровня", "Level increases"))
        };
        var tiles = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (key, label) in metrics)
        {
            long count = data.L(key, -1);
            string value = count < 0 ? "—" : key == "j"
                ? T($"{count / 1e9:N2} ГБ", $"{count / 1e9:N2} GB")
                : count.ToString("N0", CultureInfo.CurrentCulture);
            if (key == "e")
            {
                var premiumHeading = InformationText(T("Премиум", "Premium"), 17);
                premiumHeading.Margin = new Thickness(0, 10, 0, 3);
                tiles.Children.Add(premiumHeading);
            }

            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var amount = InformationText(value, 15);
            amount.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(amount, Dock.Right);
            row.Children.Add(amount);
            row.Children.Add(InformationText(label, 15));
            tiles.Children.Add(row);
        }
        panel.Children.Add(tiles);
    }

    private void RenderProjectPeople(StackPanel panel, JsonNode? entries)
    {
        foreach (var entry in entries.Items().OfType<JsonObject>())
        {
            if (entry["u"] is not JsonObject user || string.IsNullOrEmpty(user.S("objectId"))) continue;
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var avatar = Avatar(user, 38);
            avatar.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(avatar);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(InformationText($"{user.Name()} · @{user.S("username")}", 15));
            labels.Children.Add(InformationText(entry.S("w"), 13));
            row.Children.Add(labels);
            var profile = Button("", () => ShowProfile(user.S("objectId")), "InformationButton");
            profile.Content = row;
            profile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            panel.Children.Add(profile);
        }

        if (panel.Children.OfType<Button>().Any()) return;
        panel.Children.Add(InformationText(T("Список недоступен.", "List unavailable.")));
    }

    private Task ShowAbout() => ShowAbout(true);

    private Task ShowPremium() => ShowPremium(true);

    private async Task ShowPremium(bool push)
    {
        var page = OpenInformationPage(T("Премиум", "Premium"), "premium", push);
        var account = new StackPanel();
        AddInformationSection(page, account);
        AddInformationIntro(account, T("Поддержка eFur", "Support eFur"),
            T("Премиум и уровни аккаунта добавляют значки рядом с вашим именем.",
              "Premium and account levels add badges beside your name."));

        var sample = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };
        var sampleLabel = InformationText(T("Пример", "Example"), 13);
        sampleLabel.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(sampleLabel, Dock.Right);
        sample.Children.Add(sampleLabel);
        var sampleUser = Api.SignedIn ? Api.User : null;
        var sampleAvatar = Avatar(sampleUser, 42);
        sampleAvatar.Margin = new Thickness(0, 0, 10, 0);
        sample.Children.Add(sampleAvatar);
        var sampleText = InformationText((sampleUser?.Name() ?? T("Имя пользователя", "Display name")) + "  ·  P  ×15", 16);
        sampleText.VerticalAlignment = VerticalAlignment.Center;
        sample.Children.Add(sampleText);
        var sampleCard = Card(sample);
        sampleCard.SetResourceReference(Border.BackgroundProperty, "Bg");
        sampleCard.Margin = new Thickness(0, 14, 0, 8);
        account.Children.Add(sampleCard);
        if (Api.SignedIn && Api.User is JsonObject user)
        {
            bool active = DateTimeOffset.TryParse((user["p"] as JsonObject).S("iso"), out var expires) && expires > DateTimeOffset.UtcNow;
            var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var avatar = Avatar(user, 50);
            avatar.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(avatar);
            var details = new StackPanel();
            details.Children.Add(InformationText($"{user.Name()} · @{user.S("username")}", 16));
            details.Children.Add(InformationText(active
                ? T($"Премиум активен до {expires.ToLocalTime():d}", $"Premium active until {expires.ToLocalTime():d}")
                : T("Премиум не активен", "Premium inactive")));
            details.Children.Add(InformationText(T($"Уровень аккаунта · {user.L("le")}", $"Account level · {user.L("le")}")));
            row.Children.Add(details);
            account.Children.Add(row);
        }
        else
        {
            account.Children.Add(InformationText(T("Войдите, чтобы увидеть статус подписки и уровень.", "Sign in to see your subscription status and level.")));
        }

        InformationCard(page, T("Премиум на 12 месяцев", "12 months of Premium"),
            T("Значок рядом с именем, увеличенная квота загрузки и отключение рекламы в мобильном eFur.",
              "A badge by your name, a larger upload quota, and an ad-free experience in the mobile eFur app."));

        var levels = InformationCard(page, T("Уровни аккаунта", "Account levels"),
            T("Уровень отображается у имени и показывает вклад в поддержку eFur.", "Your level appears beside your name and shows your support for eFur."));
        var levelOptions = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (int increase in new[] { 1, 5, 10, 25 })
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var glyph = Glyph("premium", 22, "#E4BC4C");
            glyph.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(glyph);
            row.Children.Add(InformationText(T($"Повышение уровня на {increase}", $"Increase level by {increase}"), 16));
            levelOptions.Children.Add(row);
        }
        levels.Children.Add(levelOptions);

        var purchases = InformationCard(page, T("Мои покупки", "My purchases"),
            T("История покупок, связанных с вашим аккаунтом eFur.", "Purchase history for your eFur account."));
        await LoadPurchaseHistory(purchases);
    }

    private async Task LoadPurchaseHistory(StackPanel panel)
    {
        if (!Api.SignedIn)
        {
            panel.Children.Add(InformationText(T("Войдите, чтобы просмотреть историю покупок.", "Sign in to see purchase history.")));
            return;
        }

        var history = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
        panel.Children.Add(history);
        async Task Reload()
        {
            history.Children.Clear();
            var status = InformationText(T("Загрузка…", "Loading…"));
            history.Children.Add(status);

            var result = await ReadInformation("getPurchases");
            if (lifetime.IsCancellationRequested) return;
            if (result is not JsonArray purchases)
            {
                status.Text = T("Не удалось загрузить покупки.", "Could not load purchases.");
                return;
            }
            if (purchases.OfType<JsonObject>().FirstOrDefault() is null)
            {
                status.Text = T("Покупок пока нет.", "No purchases yet.");
                return;
            }

            history.Children.Clear();
            foreach (var purchase in purchases.OfType<JsonObject>())
                RenderPurchase(history, purchase);
        }

        var refresh = Button(T("Обновить историю", "Refresh history"), Reload, "Primary");
        refresh.HorizontalAlignment = HorizontalAlignment.Left;
        refresh.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(refresh);
        await Reload();
    }

    private void RenderPurchase(StackPanel panel, JsonObject purchase)
    {
        string product = purchase.S("p") switch
        {
            "premium_12" => T("Премиум на 12 месяцев", "12 months of Premium"),
            "level_up_1" => T("Уровень +1", "Level +1"),
            "level_up_5" => T("Уровень +5", "Level +5"),
            "level_up_10" => T("Уровень +10", "Level +10"),
            "level_up_25" => T("Уровень +25", "Level +25"),
            _ => T("Покупка eFur", "eFur purchase")
        };
        long quantity = purchase.L("q", 1);
        if (quantity > 1) product += $" ×{quantity}";
        string status = purchase.B("a") ? T("Активирована", "Activated") : T("Ожидает активации", "Awaiting activation");
        if (DateTimeOffset.TryParse(purchase.S("createdAt"), out var date))
            status += $" · {date.ToLocalTime():d}";
        var item = new StackPanel { Margin = new Thickness(0, 3, 0, 8) };
        item.Children.Add(InformationText(product, 16));
        item.Children.Add(InformationText(status, 13));
        panel.Children.Add(item);
    }

}

internal sealed class InformationSurfaceHeightConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is double height && double.IsFinite(height) ? Math.Max(0, height - 35) : 0d;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => DependencyProperty.UnsetValue;
}