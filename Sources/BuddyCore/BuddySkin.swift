import Foundation

/// The selectable character looks. The raw value is what gets persisted.
public enum BuddySkin: String, CaseIterable, Sendable, Identifiable {
    case jelly, pixel, pocket, dumpling, orca, dog, seapod, orcu, bizzapps

    public var id: String { rawValue }

    /// The look a fresh install starts with (nothing saved yet). Existing users keep what they saved.
    public static let defaultSkin: BuddySkin = .orcu

    /// The saved skin name, or the default when nothing valid is saved.
    public static func resolve(saved: String?) -> BuddySkin { saved.flatMap(BuddySkin.init(rawValue:)) ?? defaultSkin }

    /// Where Orcu's intro lives.
    public static let orcuIntroURL = "https://knowledge.bizzdev.app/"

    public var displayName: String {
        switch self {
        case .jelly: "Jelly"
        case .pixel: "Pixel"
        case .pocket: "Pocket"
        case .dumpling: "Dumpling"
        case .orca: "Orca"
        case .dog: "Dog"
        case .seapod: "Seapod"
        case .orcu: "Orcu"
        case .bizzapps: "BizzApps"
        }
    }

    public var tagline: String {
        switch self {
        case .jelly: "A glossy aurora blob that squishes and glows."
        case .pixel: "An 8-bit mascot with an antenna LED."
        case .pocket: "A pocket handheld with an LCD face."
        case .dumpling: "A pan-fried gyoza that steams when needed."
        case .orca: "A plush orca that sprays and waves."
        case .dog: "A happy pup that wags, pants and fetches your attention."
        case .seapod: "The Seapod device, with a blinking status light."
        case .orcu: "Orcu, our mascot: the orca from the onboarding film."
        case .bizzapps: "The BizzApps cube, building itself tier by tier."
        }
    }
}
