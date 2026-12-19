import { PageHeader } from "@/components/common/page";
import { ProfileSection } from "./ProfileSection";
import { PasswordSection } from "./PasswordSection";
import { SessionsSection } from "./SessionsSection";
import { InstagramSection } from "./InstagramSection";

/** Account settings: profile, password, sessions, Instagram connection. */
export default function SettingsPage() {
  return (
    <>
      <PageHeader title="Settings" description="Manage your profile, security and connected account." />
      <div className="grid gap-6 lg:grid-cols-2">
        <ProfileSection />
        <PasswordSection />
        <InstagramSection />
        <SessionsSection />
      </div>
    </>
  );
}
