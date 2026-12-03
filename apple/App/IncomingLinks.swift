#if os(iOS)
import UIKit

/// UIKit may deliver the initial URL before the SwiftUI calendar has appeared.
@MainActor
enum IncomingLinks {
    private static weak var model: CompanionModel?
    private static var initial: URL?

    static func attach(_ model: CompanionModel) {
        self.model = model
        if let pending = initial {
            initial = nil
            model.open(pending)
        }
    }

    @discardableResult
    static func receive(_ url: URL) -> Bool {
        guard url.scheme?.lowercased() == "ctrldesk" else { return false }
        if let model { model.open(url) } else { initial = url }
        return true
    }
}

@MainActor
final class LinkApplicationDelegate: NSObject, UIApplicationDelegate {
    func application(_ application: UIApplication, didFinishLaunchingWithOptions options: [UIApplication.LaunchOptionsKey:Any]? = nil) -> Bool {
        if let url = options?[.url] as? URL { IncomingLinks.receive(url) }
        return true
    }

    func application(_ application: UIApplication, open url: URL, options: [UIApplication.OpenURLOptionsKey:Any] = [:]) -> Bool {
        IncomingLinks.receive(url)
    }

    func application(_ application: UIApplication, configurationForConnecting session: UISceneSession,
                     options: UIScene.ConnectionOptions) -> UISceneConfiguration {
        for context in options.urlContexts { IncomingLinks.receive(context.url) }
        let configuration = UISceneConfiguration(name:nil,sessionRole:session.role)
        configuration.delegateClass = LinkSceneDelegate.self
        return configuration
    }
}

@MainActor
final class LinkSceneDelegate: NSObject, UIWindowSceneDelegate {
    func scene(_ scene: UIScene, willConnectTo session: UISceneSession, options: UIScene.ConnectionOptions) {
        for context in options.urlContexts { IncomingLinks.receive(context.url) }
    }

    func scene(_ scene: UIScene, openURLContexts contexts: Set<UIOpenURLContext>) {
        for context in contexts { IncomingLinks.receive(context.url) }
    }
}
#endif
