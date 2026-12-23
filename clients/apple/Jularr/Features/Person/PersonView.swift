import SwiftUI

/// A person of a title: who they are and every title they are in that the account may see.
struct PersonView: View {
    let person: CastMember
    @Environment(AppModel.self) private var model
    @Environment(\.horizontalSizeClass) private var sizeClass

    var body: some View {
        let list = model.works(of: person.id)
        TitleListPage(list: list, titles: list.titles, unreachable: Texts.personTitlesUnreachable,
                      place: .person) {
            head
            if !list.titles.isEmpty {
                Text(Texts.titles)
                    .font(.title3.bold())
                    .padding(.horizontal, 20)
                    .accessibilityAddTraits(.isHeader)
            }
        } empty: {
            EmptyPage(text: Texts.personEmpty, image: "film")
        }
        .navigationBarTitleDisplayMode(.inline)
    }

    private var head: some View {
        VStack(spacing: 6) {
            PersonPicture(person: person, size: sizeClass == .regular ? 176 : 148)
                .padding(.bottom, 8)
            Text(verbatim: person.name)
                .font(.title.bold())
                .multilineTextAlignment(.center)
                .accessibilityAddTraits(.isHeader)
                .accessibilityIdentifier("person-name")
            let role = Texts.personRole(PersonRoles.line(roleID: person.roleID, credit: person.role))
            if !role.isEmpty {
                Text(verbatim: role)
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
            }
        }
        .frame(maxWidth: .infinity)
        .padding(.horizontal, 20)
    }
}
